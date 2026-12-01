using UnityEditor;
public static class BotSurvivalCheckMenu {
 [MenuItem("Tools/RC/Survival/Check Rotation Clearance")]
 static void Run() { UnityEngine.Debug.Log(Newtonsoft.Json.JsonConvert.SerializeObject(BotConditionalLogChecks.Run())); }
}
