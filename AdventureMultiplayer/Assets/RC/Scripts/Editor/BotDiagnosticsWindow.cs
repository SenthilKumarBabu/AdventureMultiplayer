using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AdventureMultiplayer
{
    public sealed class BotDiagnosticsWindow : EditorWindow
    {
        private string selectedId, search = "";
        private Vector2 botScroll, historyScroll, detailScroll;
        private bool showStatus, followLatest = true;
        private BotDiagnosticsRecorder.Entry selectedEntry;

        private void OnEnable() => EditorApplication.playModeStateChanged += OnPlayMode;
        private void OnDisable() => EditorApplication.playModeStateChanged -= OnPlayMode;
        private void OnPlayMode(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode) { selectedId = null; selectedEntry = null; }
        }
        [MenuItem("Tools/RC/Bot Diagnostics")]
        public static void Open()
        {
            var window = GetWindow<BotDiagnosticsWindow>("Bot Diagnostics");
            window.minSize = new Vector2(800, 500);
            window.Show();
        }

        private void OnInspectorUpdate() => Repaint();

        private void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("All bots", EditorStyles.toolbarButton, GUILayout.Width(65))) { selectedId = null; selectedEntry = null; }
                search = GUILayout.TextField(search, GUI.skin.FindStyle("ToolbarSearchTextField") ?? EditorStyles.toolbarTextField, GUILayout.MinWidth(100));
                showStatus = GUILayout.Toggle(showStatus, "Heartbeats", EditorStyles.toolbarButton, GUILayout.Width(80));
                followLatest = GUILayout.Toggle(followLatest, "Follow latest", EditorStyles.toolbarButton, GUILayout.Width(85));
                bool save = GUILayout.Toggle(BotDiagnosticsRecorder.SaveToFile, "Save full log", EditorStyles.toolbarButton, GUILayout.Width(85));
                if (save != BotDiagnosticsRecorder.SaveToFile) BotDiagnosticsRecorder.SaveToFile = save;
                if (GUILayout.Button(new GUIContent("Clear view", "Clears the displayed history; saved log files are preserved."), EditorStyles.toolbarButton, GUILayout.Width(70)))
                { BotDiagnosticsRecorder.ClearView(); selectedEntry = null; }
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(BotDiagnosticsRecorder.LogPath)))
                    if (GUILayout.Button("Show log file", EditorStyles.toolbarButton, GUILayout.Width(90))) BotDiagnosticsRecorder.RevealLog();
            }

            if (!string.IsNullOrEmpty(BotDiagnosticsRecorder.FileError))
                EditorGUILayout.HelpBox("File logging error: " + BotDiagnosticsRecorder.FileError, MessageType.Warning);
            if (!EditorApplication.isPlaying)
                EditorGUILayout.HelpBox("Start a host race in Play Mode to see bot actions and reactions. History remains here after stopping; full logs are in Logs/Bots.", MessageType.Info);

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(205)))
                {
                    EditorGUILayout.LabelField("Bots", EditorStyles.boldLabel);
                    botScroll = EditorGUILayout.BeginScrollView(botScroll);
                    var known = BotDiagnosticsRecorder.Bots.Select(b => (id: b.botId, name: b.character))
                        .Concat(BotDiagnosticsRecorder.Entries.Select(e => (id: e.botId, name: e.character)))
                        .GroupBy(b => b.id).Select(g => g.First()).OrderBy(b => b.id);
                    foreach (var bot in known)
                    {
                        var live = BotDiagnosticsRecorder.Bots.FirstOrDefault(b => b.botId == bot.id);
                        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                        {
                            if (GUILayout.Toggle(selectedId == bot.id, bot.name + "  #" + bot.id, "Button"))
                            {
                                if (selectedId != bot.id) selectedEntry = null;
                                selectedId = bot.id;
                            }
                            GUILayout.Label(live?.action ?? "Recorded bot", EditorStyles.miniLabel);
                            var brain = BotDiagnosticsRecorder.FindLiveBot(bot.id);
                            using (new EditorGUI.DisabledScope(brain == null))
                                if (GUILayout.Button("Select / frame", EditorStyles.miniButton))
                                {
                                    Selection.activeGameObject = brain.gameObject;
                                    SceneView.lastActiveSceneView?.FrameSelected();
                                }
                        }
                    }
                    EditorGUILayout.EndScrollView();
                    using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                        if (GUILayout.Button("Open saved recording..."))
                        {
                            string path = EditorUtility.OpenFilePanel("Open bot recording", "Logs/Bots", "jsonl");
                            if (!string.IsNullOrEmpty(path))
                            {
                                try { BotDiagnosticsRecorder.LoadRecording(path); selectedId = null; selectedEntry = null; }
                                catch (Exception e) { EditorUtility.DisplayDialog("Could not load recording", e.Message, "OK"); }
                            }
                        }
                    EditorGUILayout.HelpBox("Watch visually: Tools > RC > Bot Cams > Show All Bots (Ctrl+Alt+B).", MessageType.None);
                }

                using (new EditorGUILayout.VerticalScope())
                {
                    var current = BotDiagnosticsRecorder.Bots.FirstOrDefault(b => b.botId == selectedId);
                    detailScroll = EditorGUILayout.BeginScrollView(detailScroll, GUILayout.Height(205));
                    EditorGUILayout.LabelField(EditorApplication.isPlaying && BotDiagnosticsRecorder.FindLiveBot(selectedId) != null
                        ? "Live state" : "Last recorded state", EditorStyles.miniBoldLabel);
                    DrawSnapshot(current);
                    EditorGUILayout.EndScrollView();
                    EditorGUILayout.LabelField("Action / reaction history  (time since entering Play Mode)", EditorStyles.boldLabel);
                    historyScroll = EditorGUILayout.BeginScrollView(historyScroll);
                    var visible = BotDiagnosticsRecorder.Entries.Where(e =>
                        (string.IsNullOrEmpty(selectedId) || e.botId == selectedId) && (showStatus || e.kind != "Status") &&
                        (string.IsNullOrEmpty(search) || (e.character + " " + e.message + " " + e.snapshot?.route)
                            .IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)).ToArray();
                    // Render a bounded tail; the complete recording is kept on disk.
                    foreach (var entry in visible.Skip(Math.Max(0, visible.Length - 300)))
                    {
                        string details = entry.snapshot == null ? entry.message :
                            entry.snapshot.action + " | " + entry.snapshot.route + " | " + entry.snapshot.controllerState +
                            "\n" + entry.snapshot.reason + (string.IsNullOrEmpty(entry.snapshot.inputs) ? "" : " Inputs: " + entry.snapshot.inputs);
                        if (GUILayout.Button($"{entry.playSeconds,7:F1}s  {entry.character} #{entry.botId}  [{entry.kind}]  {details}",
                            EditorStyles.wordWrappedMiniLabel, GUILayout.ExpandWidth(true)))
                            selectedEntry = entry;
                    }
                    if (followLatest && Event.current.type == EventType.Repaint) historyScroll.y = float.MaxValue;
                    EditorGUILayout.EndScrollView();
                    if (selectedEntry != null && !string.IsNullOrEmpty(selectedEntry.utc))
                    {
                        EditorGUILayout.LabelField("Selected event (Ctrl+C from the text field)", EditorStyles.boldLabel);
                        EditorGUILayout.SelectableLabel(JsonUtility.ToJson(selectedEntry, true), EditorStyles.textArea, GUILayout.Height(110));
                    }
                }
            }
        }

        private static void DrawSnapshot(RaceBotBrain.DebugSnapshot s)
        {
            if (s == null) { EditorGUILayout.HelpBox("Choose a bot on the left for its live decision and inputs. The history can show all bots together.", MessageType.None); return; }
            EditorGUILayout.LabelField(s.character + " #" + s.botId + " — " + s.action, EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Reason", s.reason, EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("Route / controller", s.route + " / " + s.controllerState);
            EditorGUILayout.LabelField("Ability activations", string.IsNullOrEmpty(s.abilityActivations) ? "Not recorded" : s.abilityActivations);
            EditorGUILayout.LabelField("Inputs", string.IsNullOrEmpty(s.inputs) ? "Movement only / idle" : s.inputs);
            EditorGUILayout.LabelField("Position / velocity", s.position.ToString("F2") + " / " + s.velocity.ToString("F2"));
            EditorGUILayout.LabelField("Ground / wait / mana", $"{s.grounded} / {s.waitSeconds:F1}s / {(s.mana < 0 ? "n/a" : s.mana.ToString("F0"))}");
            EditorGUILayout.LabelField("Race / checkpoint index", $"{s.raceSeconds:F1}s / {s.checkpoint}");
            EditorGUILayout.LabelField("Nearby hazards", string.IsNullOrEmpty(s.nearbyHazards) ? "None" : s.nearbyHazards);
            EditorGUILayout.LabelField("Last replan", s.lastReplan);
            EditorGUILayout.LabelField("Counters", $"Jumps {s.jumps} · waits {s.waits} · deaths {s.deaths} · recoveries {s.recoveries} · replans {s.replans} · stuck {s.stuckLevel}");
        }
    }
}
