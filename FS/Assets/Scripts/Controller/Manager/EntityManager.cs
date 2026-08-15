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
        private readonly Dictionary<long, List<int>> pendingPlayerJoins = new Dictionary<long, List<int>>();
        private readonly Dictionary<long, List<int>> pendingPlayerLeaves = new Dictionary<long, List<int>>();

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

        public void StartGame(MsgJoinGameAck joinGameAck)
        {
            allPlayers.Clear();
            pendingPlayerJoins.Clear();
            pendingPlayerLeaves.Clear();
            currentPlayerId = joinGameAck.playerId;

            if (joinGameAck.playerIds == null || joinGameAck.playerJoinFrames == null)
            {
                return;
            }

            for (int i = 0; i < joinGameAck.playerIds.Length && i < joinGameAck.playerJoinFrames.Length; i++)
            {
                SchedulePlayerJoin(joinGameAck.playerIds[i], joinGameAck.playerJoinFrames[i]);
                if (joinGameAck.playerLeaveFrames != null && i < joinGameAck.playerLeaveFrames.Length &&
                    joinGameAck.playerLeaveFrames[i] != long.MaxValue)
                {
                    SchedulePlayerLeave(joinGameAck.playerIds[i], joinGameAck.playerLeaveFrames[i]);
                }
            }
        }

        public void SchedulePlayerJoin(int playerId, long joinFrame)
        {
            AddLifecycleEvent(pendingPlayerJoins, joinFrame, playerId);
        }

        public void SchedulePlayerLeave(int playerId, long leaveFrame)
        {
            AddLifecycleEvent(pendingPlayerLeaves, leaveFrame, playerId);
        }

        public override void DoUpdate(Fix64 deltaTime)
        {
            ApplyPlayerLifecycle(_networkManager.syncFrame);
            if (!UpdateFrameInput())
            {
                return;
            }

            foreach (Player player in allPlayers)
            {
                player?.DoUpdate(deltaTime);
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
                if (allPlayers[i] == null)
                {
                    continue;
                }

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

        private void ApplyPlayerLifecycle(long logicFrame)
        {
            if (pendingPlayerLeaves.TryGetValue(logicFrame, out var leavingPlayers))
            {
                foreach (int playerId in leavingPlayers)
                {
                    if (playerId >= allPlayers.Count || allPlayers[playerId] == null)
                    {
                        continue;
                    }

                    allPlayers[playerId].DestroyView();
                    allPlayers[playerId] = null;
                    Debug.Log($"[{ClassName}] remove player {playerId} at frame {logicFrame}");
                    if (playerId == currentPlayerId && _networkManager.IsLeaving)
                    {
                        _gameManager.LocalPlayerLeft();
                    }
                }
                pendingPlayerLeaves.Remove(logicFrame);
            }

            if (pendingPlayerJoins.TryGetValue(logicFrame, out var joiningPlayers))
            {
                foreach (int playerId in joiningPlayers)
                {
                    while (allPlayers.Count <= playerId)
                    {
                        allPlayers.Add(null);
                    }

                    if (allPlayers[playerId] == null)
                    {
                        var player = new Player(playerId);
                        player.transform.Position = new FVector3((Fix64)(playerId * 2), 0, 0);
                        allPlayers[playerId] = player;
                        Debug.Log($"[{ClassName}] create player {playerId} at frame {logicFrame}");
                    }
                }
                pendingPlayerJoins.Remove(logicFrame);
            }
        }

        private static void AddLifecycleEvent(Dictionary<long, List<int>> events,
            long logicFrame, int playerId)
        {
            if (!events.TryGetValue(logicFrame, out var playersAtFrame))
            {
                playersAtFrame = new List<int>();
                events.Add(logicFrame, playersAtFrame);
            }

            if (!playersAtFrame.Contains(playerId))
            {
                playersAtFrame.Add(playerId);
            }
        }
    }
}
