using System.IO;
using UnityEditor;
public static class BotBalanceResume {
 [MenuItem("Tools/RC/Balance Test/Resume Remaining Heats")]
 static void Resume() {
  if(EditorApplication.isPlaying)throw new System.Exception("Edit mode required");
  string root=File.ReadAllText("Temp/balance-latest.txt").Trim();int heat=0;
  while(heat<5&&File.Exists(Path.Combine(root,$"heat-{heat+1}-summary.json")))heat++;
  if(heat>=5)throw new System.Exception("All heats already complete");
  SessionState.SetString("RC.Balance.Root",root);SessionState.SetInt("RC.Balance.Heat",heat);SessionState.SetBool("RC.Balance.Active",true);
  EditorApplication.isPlaying=true;
 }
}
