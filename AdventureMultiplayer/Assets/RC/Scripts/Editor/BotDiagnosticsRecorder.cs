using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace AdventureMultiplayer
{
    [InitializeOnLoad]
    public static class BotDiagnosticsRecorder
    {
        [Serializable]
        public sealed class Entry
        {
            public string utc, botId, character, kind, message;
            public float playSeconds;
            public RaceBotBrain.DebugSnapshot snapshot;
        }

        private const int MaxEntries = 5000;
        private const string PathKey = "RC.BotDiagnostics.LogPath";
        private const string SaveKey = "RC.BotDiagnostics.SaveToFile";
        private static readonly Regex Actor = new Regex(@"Bot (\d+) \('([^']+)'\)");
        private static readonly List<Entry> History = new List<Entry>();
        private static readonly Dictionary<string, string> Signatures = new Dictionary<string, string>();
        private static readonly Dictionary<string, double> LastSeen = new Dictionary<string, double>();
        private static readonly Dictionary<string, RaceBotBrain.DebugSnapshot> Snapshots = new Dictionary<string, RaceBotBrain.DebugSnapshot>();
        private static readonly Dictionary<string, RaceBotBrain> LiveBots = new Dictionary<string, RaceBotBrain>();
        private static StreamWriter writer;
        private static double nextScan, nextFlush;

        public static IReadOnlyList<Entry> Entries => History;
        public static IEnumerable<RaceBotBrain.DebugSnapshot> Bots => Snapshots.Values.OrderBy(s => s.botId);
        public static string LogPath { get; private set; }
        public static string FileError { get; private set; }
        public static bool SaveToFile
        {
            get => EditorPrefs.GetBool(SaveKey, true);
            set
            {
                EditorPrefs.SetBool(SaveKey, value);
                if (!value) CloseFile();
                else if (EditorApplication.isPlaying) OpenFile(false);
            }
        }

        static BotDiagnosticsRecorder()
        {
            LogPath = SessionState.GetString(PathKey, "");
            Application.logMessageReceived += OnLog;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += OnPlayMode;
            AssemblyReloadEvents.beforeAssemblyReload += CloseFile;
            EditorApplication.quitting += CloseFile;
            if (EditorApplication.isPlaying && SaveToFile) OpenFile(true);
            else if (!EditorApplication.isPlaying && !string.IsNullOrEmpty(LogPath) && File.Exists(LogPath))
            {
                try { LoadRecording(LogPath); }
                catch (Exception e) { FileError = e.Message; }
            }
        }

        private static void OnPlayMode(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                History.Clear(); Signatures.Clear(); LastSeen.Clear(); Snapshots.Clear(); LiveBots.Clear();
                LogPath = ""; FileError = null; nextScan = 0;
                if (SaveToFile) OpenFile(false);
            }
            else if (state == PlayModeStateChange.ExitingPlayMode) CloseFile();
        }

        private static void OpenFile(bool resume)
        {
            if (writer != null) return;
            try
            {
                string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/Bots"));
                Directory.CreateDirectory(directory);
                if (!resume || string.IsNullOrEmpty(LogPath))
                    LogPath = Path.Combine(directory, "bot-actions-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "Z.jsonl");
                writer = new StreamWriter(LogPath, true);
                SessionState.SetString(PathKey, LogPath);
                FileError = null;
            }
            catch (Exception e) { FileError = e.Message; CloseFile(); }
        }

        private static void CloseFile()
        {
            try { writer?.Dispose(); }
            catch (Exception e) { FileError = e.Message; }
            finally { writer = null; }
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused) return;
            double now = EditorApplication.timeSinceStartup;
            if (now < nextScan) return;
            nextScan = now + .2;
            LiveBots.Clear();
            foreach (var bot in UnityEngine.Object.FindObjectsByType<RaceBotBrain>(FindObjectsSortMode.None))
            {
                if (!bot.IsSpawned) continue;
                var snapshot = bot.GetDebugSnapshot();
                string id = snapshot.botId;
                LiveBots[id] = bot; Snapshots[id] = snapshot;
                string key = string.Join("|", snapshot.action, snapshot.reason, snapshot.controllerState,
                    snapshot.route, snapshot.inputs, snapshot.lastReplan, snapshot.blocker,
                    snapshot.deaths, snapshot.recoveries, snapshot.replans, snapshot.jumps, snapshot.stuckLevel);
                bool changed = !Signatures.TryGetValue(id, out string previous) || key != previous;
                if (!changed && LastSeen.TryGetValue(id, out double seen) && now - seen < 3f) continue;
                Signatures[id] = key; LastSeen[id] = now;
                Add(new Entry { botId = id, character = snapshot.character,
                    kind = changed ? "Decision" : "Status", snapshot = snapshot,
                    message = snapshot.action + ": " + snapshot.reason });
            }
            if (writer != null && now >= nextFlush)
            {
                nextFlush = now + 2f;
                try { writer.Flush(); }
                catch (Exception e) { FileError = e.Message; CloseFile(); }
            }
        }

        private static void OnLog(string message, string stack, LogType type)
        {
            if (!EditorApplication.isPlaying || !message.StartsWith("[RaceBotBrain]", StringComparison.Ordinal)) return;
            var actor = Actor.Match(message);
            if (!actor.Success) return;
            Add(new Entry { botId = actor.Groups[1].Value, character = actor.Groups[2].Value.Replace("(Clone)", ""),
                kind = type == LogType.Warning || type == LogType.Error || type == LogType.Exception ? "Warning" : "Event",
                message = message });
        }

        private static void Add(Entry entry)
        {
            entry.utc = DateTime.UtcNow.ToString("O"); entry.playSeconds = Time.time;
            History.Add(entry);
            if (History.Count > MaxEntries) History.RemoveRange(0, 250);
            if (writer == null) return;
            try { writer.WriteLine(JsonUtility.ToJson(entry)); }
            catch (Exception e) { FileError = e.Message; CloseFile(); }
        }

        public static void ClearView() => History.Clear();
        public static void LoadRecording(string path)
        {
            if (EditorApplication.isPlaying) return;
            History.Clear(); Snapshots.Clear(); LiveBots.Clear(); Signatures.Clear(); LastSeen.Clear();
            foreach (string line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                Entry entry;
                try { entry = JsonUtility.FromJson<Entry>(line); }
                catch (ArgumentException) { continue; } // A crash can leave the final line incomplete.
                if (entry == null || string.IsNullOrEmpty(entry.botId) || string.IsNullOrEmpty(entry.utc)) continue;
                // JsonUtility expands null nested classes into empty objects on disk.
                if (entry.snapshot != null && string.IsNullOrEmpty(entry.snapshot.botId)) entry.snapshot = null;
                History.Add(entry);
                if (History.Count > MaxEntries) History.RemoveRange(0, 250);
                if (entry.snapshot != null) Snapshots[entry.botId] = entry.snapshot;
            }
            LogPath = Path.GetFullPath(path);
            SessionState.SetString(PathKey, LogPath);
        }
        public static RaceBotBrain FindLiveBot(string id) => id != null && LiveBots.TryGetValue(id, out var bot) ? bot : null;
        public static void RevealLog()
        {
            try { writer?.Flush(); }
            catch (Exception e) { FileError = e.Message; CloseFile(); }
            if (!string.IsNullOrEmpty(LogPath) && File.Exists(LogPath)) EditorUtility.RevealInFinder(LogPath);
        }
    }
}
