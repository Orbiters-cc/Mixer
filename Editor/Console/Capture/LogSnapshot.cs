using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using UnityEditor;

namespace Orbiters.Logger.Editor
{
    /// <summary>
    /// Keeps the session's logs across script reloads (which wipe managed memory): what arrived since the last save is
    /// written before a reload and the store is put back after it (<see cref="SessionFile"/>). The files belong to this
    /// editor process; another session (or a crash) leaves some that are ignored and replaced.
    /// </summary>
    internal static class LogSnapshot
    {
        private static readonly SessionFile session = new SessionFile(DirectoryPath);

        public static string DirectoryPath => Path.Combine("Library", "Orbiters", "Logger", "Session");

        private static long EditorStartTicks => DateTime.UtcNow.Ticks - (long)(EditorApplication.timeSinceStartup * TimeSpan.TicksPerSecond);

        private static int ProcessId
        {
            get
            {
                try
                {
                    return Process.GetCurrentProcess().Id;
                }
                catch (Exception)
                {
                    return 0;
                }
            }
        }

        public static void Save(LogStore store, SnapshotInfo info)
        {
            session.Save(store, info, ProcessId, EditorStartTicks);
            session.Close();
        }

        /// <summary>A save before a reload failed: the last committed session stays for the next domain (see <see cref="SessionFile.MarkSaveFailed"/>).</summary>
        public static void SaveFailed() => session.MarkSaveFailed();

        public static void Delete()
        {
            session.Delete();
            try
            {
                // Where the session went before it had its own folder.
                string old = Path.Combine("Library", "Orbiters", "Logger", "session.bin");
                if (File.Exists(old))
                {
                    File.Delete(old);
                }
            }
            catch (Exception)
            {
                // Left for the next quit.
            }
        }

        // Capture the Unity clock here. Until this task completes the worker alone owns session.
        public static Task<(LogStore store, SnapshotInfo info, string problem)> LoadAsync()
        {
            int id = ProcessId;
            long start = EditorStartTicks;
            return Task.Run(() =>
            {
                try
                {
                    var store = session.Load(id, start, out var info, out var problem);
                    return (store, info, problem);
                }
                catch (Exception exception)
                {
                    return (null, null, exception.Message);
                }
            });
        }
    }
}
