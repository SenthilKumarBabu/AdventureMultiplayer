using System;
using UnityEngine;
using UnityEngine.SceneManagement;
public static class BotLocalPlayHost
{
 public static object LoadLobby()
 {
  if(!Application.isPlaying)throw new Exception("Play Mode required");
  SceneManager.LoadScene("Lobby",LoadSceneMode.Single);return "Loading test lobby in Play Mode";
 }
 public static object Start()
 {
  var net=Unity.Netcode.NetworkManager.Singleton;if(net==null)throw new Exception("Lobby is not ready");
  net.GetComponent<Unity.Netcode.Transports.UTP.UnityTransport>().SetConnectionData("127.0.0.1",7788);
  net.NetworkConfig.ConnectionApproval=false;if(!net.StartHost())throw new Exception("Local host failed");
  return net.SceneManager.LoadScene("DeathRunL1",LoadSceneMode.Single).ToString();
 }
}
