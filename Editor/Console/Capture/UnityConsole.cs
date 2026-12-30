using System;
using System.Linq.Expressions;
using System.Reflection;
using UnityEditor;

namespace Orbiters.Logger.Editor
{
    /// <summary>One entry of Unity's console, as <c>UnityEditor.LogEntries</c> keeps it.</summary>
    internal struct UnityConsoleRow
    {
        public string Message;
        public string File;
        public int Line;
        public int Column;
        public int Mode;
        public int InstanceId;
        public int CallstackStart;

        /// <summary>The message without its stack trace.</summary>
        public string Condition
        {
            get
            {
                if (string.IsNullOrEmpty(Message))
                {
                    return string.Empty;
                }

                int end = CallstackStart > 0 && CallstackStart <= Message.Length ? CallstackStart : Message.Length;
                while (end > 0 && (Message[end - 1] == '\n' || Message[end - 1] == '\r'))
                {
                    end--;
                }

                return end == Message.Length ? Message : Message.Substring(0, end);
            }
        }

        public string Stack => CallstackStart > 0 && CallstackStart < Message.Length ? Message.Substring(CallstackStart) : string.Empty;
    }

    /// <summary>
    /// Unity's console store (<c>UnityEditor.LogEntries</c>, internal), reached through compiled delegates so reading
    /// rows costs about as much as Unity's own console does. Every member degrades to "unavailable" if a future Unity
    /// changes the API; the live capture keeps working without it.
    /// </summary>
    internal static class UnityConsole
    {
        // ConsoleWindow.Mode
        public const int ModeError = 1 << 0;
        public const int ModeAssert = 1 << 1;
        public const int ModeFatal = 1 << 4;
        public const int ModeAssetImportError = 1 << 6;
        public const int ModeAssetImportWarning = 1 << 7;
        public const int ModeScriptingError = 1 << 8;
        public const int ModeScriptingWarning = 1 << 9;
        public const int ModeScriptCompileError = 1 << 11;
        public const int ModeScriptCompileWarning = 1 << 12;
        public const int ModeStickyError = 1 << 13;
        public const int ModeScriptingException = 1 << 17;
        public const int ModeGraphCompileError = 1 << 20;
        public const int ModeScriptingAssertion = 1 << 21;

        // ConsoleWindow.ConsoleFlags
        public const int FlagCollapse = 1 << 0;
        public const int FlagClearOnPlay = 1 << 1;
        public const int FlagErrorPause = 1 << 2;
        public const int FlagLogLevelLog = 1 << 7;
        public const int FlagLogLevelWarning = 1 << 8;
        public const int FlagLogLevelError = 1 << 9;
        public const int FlagShowTimestamp = 1 << 10;
        public const int FlagClearOnBuild = 1 << 11;
        public const int FlagClearOnRecompile = 1 << 12;
        public const int AllLevels = FlagLogLevelLog | FlagLogLevelWarning | FlagLogLevelError;

        private delegate void CountsDelegate(ref int errors, ref int warnings, ref int logs);
        private delegate void LinesDelegate(int row, int lines, ref int mode, ref string text);

        private static readonly Func<int> startGettingEntries;
        private static readonly Action endGettingEntries;
        private static readonly Lazy<EntryAccess> access;
        private static readonly LinesDelegate getLines;
        private static readonly CountsDelegate getCounts;
        private static readonly Func<int> getFlags;
        private static readonly Action<int, bool> setFlag;
        private static readonly Func<string> getFilteringText;
        private static readonly Action<string> setFilteringText;
        private static readonly Action clear;
        private static readonly FieldInfo consoleWindowField;

        static UnityConsole()
        {
            try
            {
                var assembly = typeof(EditorWindow).Assembly;
                var entries = assembly.GetType("UnityEditor.LogEntries");
                var entryType = assembly.GetType("UnityEditor.LogEntry");
                if (entries == null || entryType == null)
                {
                    return;
                }

                const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                // Static methods are bound directly (no expression to compile at every domain load); one whose signature
                // no longer matches gets an expression, which converts what it can.
                startGettingEntries = Bind(entries.GetMethod("StartGettingEntries", Static), () => Static0<int>(entries.GetMethod("StartGettingEntries", Static)));
                endGettingEntries = Bind(entries.GetMethod("EndGettingEntries", Static),
                    () => Expression.Lambda<Action>(Expression.Call(entries.GetMethod("EndGettingEntries", Static))).Compile());

                access = new Lazy<EntryAccess>(() =>
                {
                    try { return new EntryAccess(entries, entryType); }
                    catch (Exception) { return null; }
                });

                var row = Expression.Parameter(typeof(int), "row");
                var lines = Expression.Parameter(typeof(int), "lines");
                var mode = Expression.Parameter(typeof(int).MakeByRefType(), "mode");
                var text = Expression.Parameter(typeof(string).MakeByRefType(), "text");
                getLines = Bind(entries.GetMethod("GetLinesAndModeFromEntryInternal", Static), () => Expression.Lambda<LinesDelegate>(
                    Expression.Call(entries.GetMethod("GetLinesAndModeFromEntryInternal", Static), row, lines, mode, text), row, lines, mode, text).Compile());

                var errors = Expression.Parameter(typeof(int).MakeByRefType(), "errors");
                var warnings = Expression.Parameter(typeof(int).MakeByRefType(), "warnings");
                var logs = Expression.Parameter(typeof(int).MakeByRefType(), "logs");
                getCounts = Bind(entries.GetMethod("GetCountsByType", Static), () => Expression.Lambda<CountsDelegate>(
                    Expression.Call(entries.GetMethod("GetCountsByType", Static), errors, warnings, logs), errors, warnings, logs).Compile());

                var flagsProperty = entries.GetProperty("consoleFlags", Static);
                getFlags = Bind(flagsProperty?.GetGetMethod(true), () => Expression.Lambda<Func<int>>(Expression.Property(null, flagsProperty)).Compile());
                var bit = Expression.Parameter(typeof(int), "bit");
                var value = Expression.Parameter(typeof(bool), "value");
                setFlag = Bind(entries.GetMethod("SetConsoleFlag", Static),
                    () => Expression.Lambda<Action<int, bool>>(Expression.Call(entries.GetMethod("SetConsoleFlag", Static), bit, value), bit, value).Compile());
                getFilteringText = Bind(entries.GetMethod("GetFilteringText", Static), () => Static0<string>(entries.GetMethod("GetFilteringText", Static)));
                var filter = Expression.Parameter(typeof(string), "filter");
                setFilteringText = Bind(entries.GetMethod("SetFilteringText", Static),
                    () => Expression.Lambda<Action<string>>(Expression.Call(entries.GetMethod("SetFilteringText", Static), filter), filter).Compile());
                clear = Bind(entries.GetMethod("Clear", Static), () => Expression.Lambda<Action>(Expression.Call(entries.GetMethod("Clear", Static))).Compile());

                consoleWindowField = assembly.GetType("UnityEditor.ConsoleWindow")?.GetField("ms_ConsoleWindow", BindingFlags.NonPublic | BindingFlags.Static);
                Available = true;
            }
            catch (Exception)
            {
                Available = false;
            }
        }

        // A reload anchor reads only Lines. Compile the accessors once, on the first full row.
        private sealed class EntryAccess
        {
            public readonly Func<int, object, bool> getEntry;
            public readonly Func<object> newEntry;
            public readonly Func<object, string> entryMessage;
            public readonly Func<object, string> entryFile;
            public readonly Func<object, int> entryLine;
            public readonly Func<object, int> entryColumn;
            public readonly Func<object, int> entryMode;
            public readonly Func<object, int> entryInstanceId;
            public readonly Func<object, int> entryCallstackStart;

            public EntryAccess(Type entries, Type entryType)
            {
                const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                var row = Expression.Parameter(typeof(int), "row");
                var boxed = Expression.Parameter(typeof(object), "entry");
                getEntry = Expression.Lambda<Func<int, object, bool>>(
                    Expression.Call(entries.GetMethod("GetEntryInternal", Static), row, Expression.Convert(boxed, entryType)), row, boxed).Compile();

                newEntry = Expression.Lambda<Func<object>>(Expression.Convert(Expression.New(entryType), typeof(object))).Compile();
                entryMessage = Field<string>(entryType, "message");
                entryFile = Field<string>(entryType, "file");
                entryLine = Field<int>(entryType, "line");
                entryColumn = Field<int>(entryType, "column");
                entryMode = Field<int>(entryType, "mode");
                entryInstanceId = Field<int>(entryType, "instanceID");
                // Unity 2022.2+: where the stack trace starts in the message.
                entryCallstackStart = entryType.GetField("callstackTextStartUTF16", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null
                    ? Field<int>(entryType, "callstackTextStartUTF16")
                    : null;
            }
        }

        /// <summary>False when this Unity version's console can't be read: history import and enrichment are skipped.</summary>
        public static bool Available { get; }

        private static Func<T> Static0<T>(MethodInfo method) => Expression.Lambda<Func<T>>(Expression.Call(method)).Compile();

        private static T Bind<T>(MethodInfo method, Func<T> expression) where T : class
        {
            if (method != null)
            {
                try
                {
                    return (T)(object)Delegate.CreateDelegate(typeof(T), method);
                }
                catch (ArgumentException)
                {
                    // The signature changed: the expression below converts or fails like before.
                }
            }

            return expression();
        }

        private static Func<object, T> Field<T>(Type type, string name)
        {
            var boxed = Expression.Parameter(typeof(object), "entry");
            return Expression.Lambda<Func<object, T>>(Expression.Field(Expression.Convert(boxed, type), name), boxed).Compile();
        }

        public static int Flags
        {
            get
            {
                try
                {
                    return Available ? getFlags() : AllLevels;
                }
                catch (Exception)
                {
                    return AllLevels;
                }
            }
        }

        public static bool HasFlag(int flag) => (Flags & flag) != 0;

        public static void SetFlag(int flag, bool on)
        {
            if (!Available)
            {
                return;
            }

            try
            {
                setFlag(flag, on);
            }
            catch (Exception)
            {
                // Unity changed the API: leave its console as it is.
            }
        }

        /// <summary>Rows are every entry in order only when Unity's console shows everything (no collapse, levels or search).</summary>
        public static bool RowsAreComplete
        {
            get
            {
                if (!Available)
                {
                    return false;
                }

                int flags = Flags;
                if ((flags & FlagCollapse) != 0 || (flags & AllLevels) != AllLevels)
                {
                    return false;
                }

                try
                {
                    return string.IsNullOrEmpty(getFilteringText());
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// True when a Unity Console window may be showing (or this Unity doesn't tell): settings borrowed by
        /// <see cref="ShowAll"/> are then given back after each slice, so the user never sees them changed.
        /// </summary>
        public static bool ConsoleWindowMayShow
        {
            get
            {
                if (consoleWindowField == null)
                {
                    return true;
                }

                try
                {
                    // Unity sets it while a Console window exists (open, even in a hidden tab) and clears it when it closes.
                    return consoleWindowField.GetValue(null) as UnityEngine.Object != null;
                }
                catch (Exception)
                {
                    return true;
                }
            }
        }

        /// <summary>
        /// Unity's console borrowed to list every entry in order (collapse, level filters and search off, timestamps on
        /// when asked), held for a whole history import and then given back. Each change of those settings costs Unity a
        /// pass over all its entries, so they change once per import instead of once per slice.
        /// <para>
        /// Only the settings this changed are given back, and only those still as this set them (the user may have
        /// changed one since). What was borrowed is also kept in EditorPrefs, so an editor that crashed mid-import gets
        /// its console settings back at the next start (<see cref="Recover"/>). Main thread only.
        /// </para>
        /// </summary>
        public static class ShowAll
        {
            // One journal per project (EditorPrefs are shared by every editor of this user), owned by one editor process.
            private static string RecoveryPref => "Orbiters.Logger.BorrowedConsole." +
                                                  TextTable.Hash(UnityEngine.Application.dataPath ?? string.Empty).ToString("x8");
            private static readonly int[] Borrowable = { FlagCollapse, FlagLogLevelLog, FlagLogLevelWarning, FlagLogLevelError, FlagShowTimestamp };
            private static int changedBits;
            private static int savedFlags;
            private static bool changedFilter;
            private static string savedFilter = string.Empty;

            /// <summary>Some of Unity's console settings are borrowed right now.</summary>
            public static bool Held => changedBits != 0 || changedFilter;

            /// <summary>
            /// Makes Unity's console list every entry in order. True when a setting had to change now (Unity re-filtered
            /// its entries); false when it already did, or this Unity's console can't be changed.
            /// </summary>
            public static bool Take(bool timestamps)
            {
                if (!Available)
                {
                    return false;
                }

                try
                {
                    int flags = getFlags();
                    int wanted = (flags & ~FlagCollapse) | AllLevels | (timestamps ? FlagShowTimestamp : 0);
                    int change = flags ^ wanted;
                    string filter = getFilteringText() ?? string.Empty;
                    if (change == 0 && filter.Length == 0)
                    {
                        return false;
                    }

                    // Remember the user's value of each setting the first time it is borrowed.
                    int fresh = change & ~changedBits;
                    savedFlags = (savedFlags & ~fresh) | (flags & fresh);
                    changedBits |= change;
                    if (filter.Length > 0 && !changedFilter)
                    {
                        savedFilter = filter;
                        changedFilter = true;
                    }

                    SaveRecovery();
                    foreach (int flag in Borrowable)
                    {
                        if ((change & flag) != 0)
                        {
                            setFlag(flag, (wanted & flag) != 0);
                        }
                    }

                    if (filter.Length > 0)
                    {
                        setFilteringText(string.Empty);
                    }

                    return true;
                }
                catch (Exception)
                {
                    return false;
                }
            }

            /// <summary>Gives Unity's console its settings back. Nothing happens when none are borrowed.</summary>
            public static void Release()
            {
                if (!Held)
                {
                    return;
                }

                try
                {
                    if (changedFilter && string.IsNullOrEmpty(getFilteringText()))
                    {
                        setFilteringText(savedFilter);
                    }

                    int flags = getFlags();
                    foreach (int flag in Borrowable)
                    {
                        if ((changedBits & flag) == 0)
                        {
                            continue;
                        }

                        bool saved = (savedFlags & flag) != 0;
                        // Still what this set (the opposite of the user's value): give the user's value back.
                        if (((flags & flag) != 0) != saved)
                        {
                            setFlag(flag, saved);
                        }
                    }
                }
                catch (Exception)
                {
                    // Unity changed the API: leave its console as it is.
                }
                finally
                {
                    changedBits = 0;
                    savedFlags = 0;
                    changedFilter = false;
                    savedFilter = string.Empty;
                    ClearRecovery();
                }
            }

            /// <summary>Gives back settings an earlier editor borrowed and never returned (it crashed mid-import).</summary>
            public static void Recover()
            {
                try
                {
                    string saved = EditorPrefs.GetString(RecoveryPref, string.Empty);
                    if (string.IsNullOrEmpty(saved))
                    {
                        return;
                    }

                    var parts = saved.Split(new[] { ';' }, 6);
                    if (parts.Length == 6 && int.TryParse(parts[0], out int owner) && long.TryParse(parts[1], out long started) &&
                        !(owner == CurrentProcess && started == StartTicks(CurrentProcess)) && IsRunning(owner, started))
                    {
                        // The editor that borrowed them still runs (the same process id and start time): not ours.
                        return;
                    }

                    if (Available && parts.Length == 6 && int.TryParse(parts[2], out int bits) && int.TryParse(parts[3], out int values))
                    {
                        changedBits = bits;
                        savedFlags = values;
                        changedFilter = parts[4] == "1";
                        savedFilter = parts[5];
                        Release();
                    }

                    ClearRecovery();
                }
                catch (Exception)
                {
                    // Nothing to give back with.
                }
            }

            private static void SaveRecovery()
            {
                try
                {
                    EditorPrefs.SetString(RecoveryPref, CurrentProcess + ";" + StartTicks(CurrentProcess) + ";" + changedBits + ";" + savedFlags + ";" + (changedFilter ? "1" : "0") + ";" + savedFilter);
                }
                catch (Exception)
                {
                    // Only the crash recovery is lost.
                }
            }

            private static int CurrentProcess
            {
                get
                {
                    try
                    {
                        return System.Diagnostics.Process.GetCurrentProcess().Id;
                    }
                    catch (Exception)
                    {
                        return 0;
                    }
                }
            }

            // When a process started (UTC ticks), or 0 when it doesn't exist or can't be asked.
            private static long StartTicks(int processId)
            {
                try
                {
                    using (var process = System.Diagnostics.Process.GetProcessById(processId))
                    {
                        return process.HasExited ? 0L : process.StartTime.ToUniversalTime().Ticks;
                    }
                }
                catch (Exception)
                {
                    return 0L;
                }
            }

            // The very process that wrote a journal: its id alone could have been given to a new process since.
            internal static bool IsRunning(int processId, long startTicks) => startTicks != 0L && StartTicks(processId) == startTicks;

            private static void ClearRecovery()
            {
                try
                {
                    if (EditorPrefs.HasKey(RecoveryPref))
                    {
                        EditorPrefs.DeleteKey(RecoveryPref);
                    }
                }
                catch (Exception)
                {
                    // Only the crash recovery is affected.
                }
            }
        }

        /// <summary>Entries in Unity's console, whatever its filters show.</summary>
        public static int Total()
        {
            if (!Available)
            {
                return 0;
            }

            try
            {
                int errors = 0, warnings = 0, logs = 0;
                getCounts(ref errors, ref warnings, ref logs);
                return errors + warnings + logs;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        public static void Clear()
        {
            if (!Available)
            {
                return;
            }

            try
            {
                clear();
            }
            catch (Exception)
            {
                // Nothing to clear with.
            }
        }

        public static LogVariant VariantOf(int mode)
        {
            if ((mode & ModeScriptCompileError) != 0)
            {
                return LogVariant.CompileError;
            }

            if ((mode & ModeScriptCompileWarning) != 0)
            {
                return LogVariant.CompileWarning;
            }

            if ((mode & ModeScriptingException) != 0)
            {
                return LogVariant.Exception;
            }

            if ((mode & (ModeAssert | ModeScriptingAssertion)) != 0)
            {
                return LogVariant.Assert;
            }

            if ((mode & (ModeError | ModeFatal | ModeAssetImportError | ModeScriptingError | ModeStickyError | ModeGraphCompileError)) != 0)
            {
                return LogVariant.Error;
            }

            if ((mode & (ModeAssetImportWarning | ModeScriptingWarning)) != 0)
            {
                return LogVariant.Warning;
            }

            return LogVariant.Log;
        }

        /// <summary>
        /// Reads rows between <see cref="Open"/> and <see cref="Dispose"/>, like Unity's console window does each repaint.
        /// </summary>
        public sealed class Reader : IConsoleRows
        {
            private object entry;
            private bool open;

            private Reader() { }

            /// <summary>Rows Unity's console shows right now (all entries when <see cref="RowsAreComplete"/>).</summary>
            public int Count { get; private set; }

            public static Reader Open()
            {
                if (!Available)
                {
                    return null;
                }

                try
                {
                    var reader = new Reader();
                    reader.Count = startGettingEntries();
                    reader.open = true;
                    return reader;
                }
                catch (Exception)
                {
                    return null;
                }
            }

            /// <summary>The first <paramref name="lines"/> lines of a row as the console shows them (with "[hh:mm:ss] " when timestamps are on).</summary>
            public string Lines(int row, int lines, out int mode)
            {
                mode = 0;
                string text = string.Empty;
                getLines(row, lines, ref mode, ref text);
                return text ?? string.Empty;
            }

            public bool TryRead(int row, out UnityConsoleRow result)
            {
                result = default;
                if (row < 0 || row >= Count) return false;
                var fields = access.Value;
                if (fields == null) return false;
                if (entry == null)
                {
                    // The internal constructor can change even when binding the members succeeded.
                    try { entry = fields.newEntry(); }
                    catch (Exception) { return false; }
                }
                if (!fields.getEntry(row, entry)) return false;

                result.Message = fields.entryMessage(entry) ?? string.Empty;
                result.File = fields.entryFile(entry);
                result.Line = fields.entryLine(entry);
                result.Column = fields.entryColumn(entry);
                result.Mode = fields.entryMode(entry);
                result.InstanceId = fields.entryInstanceId(entry);
                result.CallstackStart = fields.entryCallstackStart != null ? fields.entryCallstackStart(entry) : -1;
                if (result.CallstackStart < 0)
                {
                    result.CallstackStart = GuessCallstackStart(result.Message);
                }

                return true;
            }

            public void Dispose()
            {
                if (!open)
                {
                    return;
                }

                open = false;
                try
                {
                    endGettingEntries();
                }
                catch (Exception)
                {
                    // Already closed.
                }
            }
        }

        // Older Unity: the stack trace starts at the first line that looks like a frame.
        private static int GuessCallstackStart(string message)
        {
            int index = 0;
            while (index < message.Length)
            {
                int end = message.IndexOf('\n', index);
                if (end < 0)
                {
                    break;
                }

                int next = end + 1;
                if (next < message.Length)
                {
                    int lineEnd = message.IndexOf('\n', next);
                    string line = lineEnd < 0 ? message.Substring(next) : message.Substring(next, lineEnd - next);
                    if (line.Contains(" (at ") || line.StartsWith("UnityEngine.", StringComparison.Ordinal) || line.Contains(":") && line.Contains(" ("))
                    {
                        return next;
                    }
                }

                index = next;
            }

            return message.Length;
        }

        /// <summary>"[21:50:43] text" → seconds since midnight and the text, when Unity's console shows timestamps.</summary>
        public static bool TrySplitTimestamp(string line, out int secondsOfDay, out string text)
        {
            secondsOfDay = -1;
            text = line ?? string.Empty;
            if (line == null || line.Length < 11 || line[0] != '[' || line[3] != ':' || line[6] != ':' || line[9] != ']')
            {
                return false;
            }

            int Digit(int i) => line[i] - '0';
            for (int i = 1; i < 9; i++)
            {
                if (i != 3 && i != 6 && (line[i] < '0' || line[i] > '9'))
                {
                    return false;
                }
            }

            secondsOfDay = (Digit(1) * 10 + Digit(2)) * 3600 + (Digit(4) * 10 + Digit(5)) * 60 + Digit(7) * 10 + Digit(8);
            text = line.Length > 10 && line[10] == ' ' ? line.Substring(11) : line.Substring(10);
            return true;
        }
    }
}
