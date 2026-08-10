using System.Collections.Generic;
using FixMath.NET;
using FS.Logic;
using FS.Math;
using FS.Model;
using UnityEngine;

namespace FS.Manager
{
    public class EntityManager:MonoBaseManager
    {
        private string ClassName = "";
        private static EntityManager _instance;
        public static EntityManager Instance => _instance;
        public static List<Player> allPlayers = new List<Player>();
        public int currentPlayerId = 0;
        private NetworkManager _networkManager;
        private GameManager _gameManager;

        public override void DoAwake()
        {
            ClassName = GetType().Name;
            _instance = this;
        }


        public override void DoStart()
        {
            _gameManager = GameManager.Instance;
            _networkManager = NetworkManager.Instance;
        }


        public void AddUser() 
        {
            
            
        }


        public void StartGame(MsgStartGame msgStartGame)
        {
            allPlayers.Clear();
            for(int i = 0;i<msgStartGame.playerCount;i++)
            {
                Player np = new Player(i);
                
                Debug.Log($"[{ClassName}] create player {i}");
                np.transform.Position = new FVector3(0, 0, 0);
                allPlayers.Add(np);
            }

            currentPlayerId = msgStartGame.playerId;
        }

        public override void DoUpdate(Fix64 deltaTime)
        {
            if (!UpdateFrameInput())
            {
                return;
            }

            foreach (Player player in allPlayers)
            {
                player.DoUpdate(deltaTime);
            }
        }

        public bool UpdateFrameInput()
        {
            var currentFrameInput = _networkManager.GetCurrentFrameInput();
            if (currentFrameInput == null || currentFrameInput.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < allPlayers.Count; i++)
            {
                if (currentFrameInput.Length <= i)
                {
                    Debug.LogError($"[{ClassName}] input length {currentFrameInput.Length} is less than or equal to player index {i}");
                    return false;
                }
                if(currentFrameInput[i] == null)
                {
                    Debug.LogError($"[{ClassName}] Current frame input for player {i} is null.");
                    return false;   
                }
                allPlayers[i].InputInfos.keyboardInput = currentFrameInput[i].keyboardInput;
                allPlayers[i].InputInfos.mouseInput = currentFrameInput[i].mouseInput;
            }

            return true;
        }
    }
}
