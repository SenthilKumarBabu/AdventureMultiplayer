using System;
using System.IO;
using System.Collections.Generic;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEditor;
using UnityEngine;
using Newtonsoft.Json;
public static class BotBalanceAssetChecks
{
 [MenuItem("Tools/RC/Balance Test/Align Gale Mana")]
 public static void AlignGaleMana()
 {
  if(EditorApplication.isPlaying)throw new Exception("Edit mode required");
  const string path="Assets/RC/Prefabs/LilyBot.prefab";
  var root=PrefabUtility.LoadPrefabContents(path);
  try {
   var source=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/RC/Prefabs/LilyPlayer.prefab").GetComponent<ManaSystem>();
   if(source==null)throw new Exception("Playable Gale mana missing");
   var mana=root.GetComponent<ManaSystem>();
   if(mana==null){mana=root.AddComponent<ManaSystem>();EditorUtility.CopySerialized(source,mana);PrefabUtility.SaveAsPrefabAsset(root,path);}
  } finally {PrefabUtility.UnloadPrefabContents(root);}
  Validate();
 }
 [MenuItem("Tools/RC/Balance Test/Validate Shared Character Stats")]
 public static void Validate()
 {
  var checks=new List<string>();
  foreach(string name in new[]{"Lily","Blaze","Bolt","Bruno","Spike"}){
   var player=AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/RC/Prefabs/{name}Player.prefab");
   var bot=AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/RC/Prefabs/{name}Bot.prefab");
   var a=player.GetComponent<PlayerStatsManager>().stats[0];var b=bot.GetComponent<PlayerStatsManager>().stats[0];
   if(a!=b)throw new Exception(name+" player/bot stats differ");
   var am=player.GetComponent<ManaSystem>();var bm=bot.GetComponent<ManaSystem>();
   if(am==null||bm==null)throw new Exception(name+" missing mana");
   foreach(string field in new[]{"_maxMana","_minMana","_regenRate","_regenDelay","_drainRate"})
    if(new SerializedObject(am).FindProperty(field).floatValue!=new SerializedObject(bm).FindProperty(field).floatValue)throw new Exception(name+" mismatched "+field);
   checks.Add(name+": shared "+a.name+", matching mana limits");
  }
  Directory.CreateDirectory("Logs/Bots");File.WriteAllText("Logs/Bots/balance-asset-checks.json",JsonConvert.SerializeObject(new{utc=DateTime.UtcNow,checks},Formatting.Indented));
  Debug.Log("[BalanceChecks] All five player/bot stat references and mana limits match.");
 }
}
