using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Orbiters.Logger.Editor
{
    // Unity reads a large text Mesh from start to finish on every GetDependencies call. Prove only
    // the common empty answer on a worker. Anything else, including sub-assets, stays with Unity.
    internal static class StandaloneMesh
    {
        private const int Block = 128 * 1024;
        private const string Header = "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!43 &4300000\nMesh:\n";
        private const string Tail = "  m_StreamData:\n    serializedVersion: 2\n    offset: 0\n    size: 0\n    path:";
        private static readonly byte[] GuidKey = Encoding.ASCII.GetBytes("guid");
        private static readonly byte[] Document = Encoding.ASCII.GetBytes("---");

        internal readonly struct Stamp : IEquatable<Stamp>
        {
            private readonly Hash128 hash;
            private readonly long length, written, metaLength, metaWritten;
            internal readonly string Guid;

            internal Stamp(string path, FileInfo file, FileInfo meta)
            {
                hash = AssetDatabase.GetAssetDependencyHash(path);
                Guid = AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets);
                length = file.Length;
                written = file.LastWriteTimeUtc.Ticks;
                metaLength = meta.Length;
                metaWritten = meta.LastWriteTimeUtc.Ticks;
            }

            internal bool Valid => hash.isValid && !string.IsNullOrEmpty(Guid);
            public bool Equals(Stamp other) => hash == other.hash && Guid == other.Guid && length == other.length &&
                written == other.written && metaLength == other.metaLength && metaWritten == other.metaWritten;
        }

        // Main thread only. Keep neither Unity's paths nor an inconclusive scan.
        private static readonly Dictionary<string, Stamp> Empty = new Dictionary<string, Stamp>(StringComparer.Ordinal);

        internal static bool Candidate(string path, string file, out Stamp stamp)
        {
            stamp = default;
            if (!path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                var asset = new FileInfo(file);
                if (!asset.Exists || asset.Length < 1024 * 1024) return false;
                var meta = new FileInfo(file + ".meta");
                if (!meta.Exists || meta.Length > 4096 || AssetDatabase.GetMainAssetTypeAtPath(path) != typeof(Mesh)) return false;
                stamp = new Stamp(path, asset, meta);
                return stamp.Valid;
            }
            catch (Exception) { return false; }
        }

        internal static bool Known(string path, Stamp stamp) => Empty.TryGetValue(path, out var saved) && stamp.Equals(saved);

        internal static bool Remember(string path, string file, Stamp stamp)
        {
            if (!Candidate(path, file, out var current) || !current.Equals(stamp)) return false;
            if (Empty.Count >= 1024) Empty.Clear();
            Empty[path] = stamp;
            return true;
        }

        internal static bool Check(string file, string guid)
        {
            try
            {
                // Shared like the mesh below: on Windows a plain read would have Unity's own save of the .meta refused.
                string meta;
                using (var reader = new StreamReader(new FileStream(file + ".meta", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
                    meta = reader.ReadToEnd().Replace("\r\n", "\n");
                if (meta.TrimEnd() != "fileFormatVersion: 2\nguid: " + guid +
                    "\nNativeFormatImporter:\n  externalObjects: {}\n  mainObjectFileID: 4300000\n  userData: \n  assetBundleName: \n  assetBundleVariant:") return false;

                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
                var buffer = ArrayPool<byte>.Shared.Rent(Block + 128);
                try { return CheckDocument(stream, buffer); }
                finally { ArrayPool<byte>.Shared.Return(buffer); }
            }
            catch (Exception) { return false; }
        }

        private static bool CheckDocument(Stream stream, byte[] buffer)
        {
            int kept = 0;
            while (true)
            {
                int read = stream.Read(buffer, kept, Block);
                if (read == 0) break;
                int end = kept + read;
                int start = 0;
                if (kept == 0)
                {
                    if (read < 128) return false;
                    string header = Encoding.ASCII.GetString(buffer, 0, 128);
                    if (header.StartsWith(Header, StringComparison.Ordinal)) start = Header.Length;
                    else if (header.StartsWith(Header.Replace("\n", "\r\n"), StringComparison.Ordinal)) start = Header.Length + 4;
                    else return false;
                }

                // Even a quoted guid or escaped key is grounds to ask Unity. Overlap also covers
                // a second document marker or reference split between two reads.
                var bytes = buffer.AsSpan(start, end - start);
                if (bytes.IndexOf(GuidKey) >= 0 || bytes.IndexOf(Document) >= 0 ||
                    bytes.IndexOfAny((byte)0, (byte)'\\', (byte)'!') >= 0) return false;
                kept = Math.Min(128, end - start);
                Buffer.BlockCopy(buffer, end - kept, buffer, 0, kept);
            }

            return Encoding.ASCII.GetString(buffer, 0, kept).Replace("\r\n", "\n").TrimEnd().EndsWith(Tail, StringComparison.Ordinal);
        }
    }
}
