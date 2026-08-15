using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FS.Logic;
using FS.Math;
using FS.Model;
using FS.Network;
using NLog;

namespace FS.Server
{
    struct PlayerInfo
    {
        public ClientSession session;
        public int playerId;
        public int sessionId;
    }

    class PlayerLifetime
    {
        public int playerId;
        public long joinFrame;
        public long leaveFrame = long.MaxValue;
    }
    
    
    public class Room
    {
 
        List<PlayerInfo> players = new List<PlayerInfo>(MaxPlayer);
        public HashSet<int> playerId = new HashSet<int>();

        private static SpinLock _spinLock = new SpinLock();
        public int playerCount = 0;

        public const int MaxPlayer = 2;
        private const int JoinActivationLeadFrames = 3;
        private const int LeaveActivationLeadFrames = 0;
        private const int LeaveRecipientRetentionFrames = 4;
        private const int InputTimeoutMilliseconds = 100;

        private static Logger logger = LogManager.GetCurrentClassLogger();
    
        private bool isStart = false;

        private long frame = 0;
        public long Frame => frame;
        private MsgFrameInput broadcastFrameInput;
        //private PlayerInputInfo[] nextFrameOpt = new PlayerInputInfo[MaxPlayer];//当前帧玩家输入
        private bool[] recvedInputMsg = new bool[MaxPlayer];
        private bool needClear = false;
        private Dictionary<long,PlayerInputInfo[]> tick2PlayerInfo = new Dictionary<long, PlayerInputInfo[]>();//玩家输入记录
        private readonly Dictionary<int, long> playerJoinFrames = new Dictionary<int, long>();
        private readonly Dictionary<int, long> playerLeaveFrames = new Dictionary<int, long>();
        private readonly List<PlayerLifetime> playerLifetimes = new List<PlayerLifetime>();
        private readonly SortedDictionary<long, MsgFrameInput> frameHistory = new SortedDictionary<long, MsgFrameInput>();
        private DateTime frameInputDeadlineUtc;
        public Room()
        {
            players.Capacity = MaxPlayer;
            for (int i = 0; i < MaxPlayer; i++)
            {
                players.Add(new PlayerInfo
                {
                    session = null,
                    playerId = -1,
                    sessionId = -1
                });
            }

            for (int i = 0; i < MaxPlayer; i++)
            {
                recvedInputMsg [i] = false;
            }
            broadcastFrameInput = new MsgFrameInput()
            {
                frameId = 0,
                playerId = -1,
                inputCount = 0,
                inputs = null,
            };
            //nextFrameOpt.Capacity = MaxPlayer;
            // for (int i = 0; i < MaxPlayer; i++)
            // {
            //     nextFrameOpt[i] = (new PlayerInputInfo()
            //     {
            //         keyboardInput = FVector2.Zero,
            //         mouseInput = FVector2.Zero
            //     });
            // }
        }

        public void DoUpdate()
        {
            var lockTaken = false;
            if (isStart)
            {
                //if(inputMgsRecvCount != playerCount){return;}
                try
                {

                    _spinLock.Enter(ref lockTaken);
                    //logger.Warn("[Doupdate]Get Lock");
                    bool inputTimedOut = DateTime.UtcNow >= frameInputDeadlineUtc;
                    bool hasRequiredPlayer = playerId.Any(id =>
                        !playerLeaveFrames.ContainsKey(id) && playerJoinFrames[id] <= frame);
                    if (!tick2PlayerInfo.TryGetValue(frame, out var toSend))
                    {
                        if (!inputTimedOut && hasRequiredPlayer)
                        {
                            return;
                        }

                        toSend = new PlayerInputInfo[MaxPlayer];
                        tick2PlayerInfo.Add(frame, toSend);
                    }

                    foreach (var id in playerId)
                    {
                        bool isLeaving = playerLeaveFrames.ContainsKey(id);
                        if (!isLeaving && playerJoinFrames[id] <= frame &&
                            toSend[id] == null && !inputTimedOut)
                        {
                            return;
                        }
                    }

                    for (int i = 0; i < MaxPlayer; i++)
                    {
                        bool hasLeftLogic = playerLeaveFrames.TryGetValue(i, out var leaveFrame) &&
                                            leaveFrame <= frame;
                        if (hasLeftLogic || toSend[i] == null)
                        {
                            toSend[i] = CreateDefaultInput();
                        }
                    }
                    needClear = true;
                    
                    
                    // broadcastFrameInput.inputCount = playerCount;
                    // broadcastFrameInput.frameId = frame;
                    // //broadcastFrameInput.inputs = new PlayerInputInfo[MaxPlayer];
                    // for (int i = 0; i < MaxPlayer; i++)
                    // {
                    //     broadcastFrameInput.inputs[i] = nextFrameOpt[i];
                    // }
                    // logger.Info("frame aregg cmpt:\n");
                    // for (int i = 0; i < MaxPlayer; i++)
                    // {
                    //     PlayerInputInfo playerInputInfo = broadcastFrameInput.inputs[i];
                    //     
                    //     logger.Info($"{i} {playerInputInfo.keyboardInput} {playerInputInfo.mouseInput}");
                    // }
                    // for (int i = 0; i < players.Count; i++)
                    // {
                    //     
                    //     if (players[i].playerId >= 0)
                    //     {
                    //         //_msgFrameInput.delteTime = 0;
                    //         // _msgFrameInput.playerId = players[i].playerId;
                    //         // _msgFrameInput.frameId = frame;
                    //         // //logger.Info($"Send to {players[i].playerId}");
                    //         logger.Info($"Send frame input to player {players[i].playerId} session {players[i].sessionId}");
                    //         players[i].session.Send(broadcastFrameInput);
                    //     }
                    // }
                    broadcastFrameInput.frameId = frame;
                    broadcastFrameInput.serverFrame = frame + 1;
                    broadcastFrameInput.inputCount = playerCount;
                    broadcastFrameInput.inputs = toSend;
                    frameHistory[frame] = CloneFrameInput(broadcastFrameInput, frame + 1);
                    // Per-frame logging easily makes the server loop slower than the client.
                    // logger.Info($"frame send {frame}\n");
                    BoardCastFrameInput(broadcastFrameInput);
                    
                }
                finally
                {
                    if(lockTaken){
                        _spinLock.Exit();
                       // logger.Warn("[Doupdate]Release Lock");
                    }
                    
                }


                //logger.Info($"Logic Frame : {frame}");
            }
                            

        }

        public void DoLateUpdate()
        {
            if (isStart&&needClear)
            {
                bool lockTaken = false;
                try
                {
                    _spinLock.Enter(ref lockTaken);
                    needClear = false;
                    //logger.Warn("[DoLateUpdate]Get Lock");

                    tick2PlayerInfo.Remove(frame);
                    // for (int i = 0; i < MaxPlayer; i++)
                    // {
                    //     nextFrameOpt[i] = new PlayerInputInfo()
                    //     {
                    //         keyboardInput = FVector2.Zero,
                    //         mouseInput = FVector2.Zero
                    //     };
                    // }

                    //inputMgsRecvCount = 0;
                }
                finally
                {
                    if (lockTaken)
                    {
                        _spinLock.Exit();
                        //logger.Warn("[DoLateUpdate]Release Lock");

                    }

                }


                frame++;
                FinalizePlayerLeaves();
                frameInputDeadlineUtc = DateTime.UtcNow.AddMilliseconds(InputTimeoutMilliseconds);
            }
        }
        
        public void AddSession(ClientSession session, int sessionId)
        {
            logger.Info($"Attach session {sessionId} from {session.GetRemoteAddress()}");
            session.OnDisconnectHandle += DoExit;
            session.DoAwake();
            session.DoStart(this);
        }

        public void JoinPlayer(ClientSession session, MsgJoinGame joinGame)
        {
            if (FindPlayerId(session) >= 0)
            {
                return;
            }

            if(playerCount >= MaxPlayer)
            {
                _ = session.Send(new MsgCtl()
                {
                    CtlType = NetworkCtlType.RST
                });
                logger.Info("Room is full");
                session.Disconnect();
                return;
            }
            
            int id = 3;
            for (int i = 0; i < MaxPlayer; i++)
            {
                if (!playerId.Contains(i))
                {
                    id = i;
                    break;
                }
            }

            long joinFrame = isStart ? frame + JoinActivationLeadFrames : 0;
            playerId.Add(id);
            playerJoinFrames[id] = joinFrame;
            playerLifetimes.Add(new PlayerLifetime
            {
                playerId = id,
                joinFrame = joinFrame
            });
            playerCount++;

            logger.Info($"Add player {id}, join frame {joinFrame}, server frame {frame}");
            players[id] = new PlayerInfo()
            {
                session = session,
                playerId = id,
                sessionId = id
            };
            logger.Info($"Player {session.GetRemoteAddress()} join room {id}");

            if (!isStart)
            {
                isStart = true;
                frameInputDeadlineUtc = DateTime.UtcNow.AddMilliseconds(InputTimeoutMilliseconds);
            }

            var joined = new MsgPlayerJoined
            {
                playerId = id,
                playerCount = playerCount,
                joinFrame = joinFrame,
                serverFrame = frame
            };

            var lifetimes = playerLifetimes.OrderBy(lifetime => lifetime.joinFrame).ToArray();
            var ack = new MsgJoinGameAck
            {
                playerId = id,
                playerCount = playerCount,
                serverFrame = frame,
                playerIds = lifetimes.Select(lifetime => lifetime.playerId).ToArray(),
                playerJoinFrames = lifetimes.Select(lifetime => lifetime.joinFrame).ToArray(),
                playerLeaveFrames = lifetimes.Select(lifetime => lifetime.leaveFrame).ToArray()
            };

            var history = frameHistory.Values
                .Select(historyFrame => CloneFrameInput(historyFrame, frame))
                .ToArray();

            _ = SendJoinState(session, ack, history, joined);
            BroadcastPlayerJoined(joined, id);
        }

        private async Task SendJoinState(ClientSession session, MsgJoinGameAck ack,
            MsgFrameInput[] history, MsgPlayerJoined joined)
        {
            await session.Send(ack);
            foreach (var historyFrame in history)
            {
                await session.Send(historyFrame);
            }
            await session.Send(joined);
        }

        private void BroadcastPlayerJoined(MsgPlayerJoined joined, int exceptPlayerId)
        {
            foreach (var id in playerId)
            {
                if (id != exceptPlayerId && players[id].session != null)
                {
                    _ = players[id].session.Send(joined);
                }
            }
        }

        public void LeavePlayer(ClientSession session)
        {
            int id = FindPlayerId(session);
            if (id >= 0)
            {
                SchedulePlayerLeave(id);
            }
        }

        private void SchedulePlayerLeave(int id)
        {
            if (!playerId.Contains(id) || playerLeaveFrames.ContainsKey(id))
            {
                return;
            }

            long leaveFrame = frame + LeaveActivationLeadFrames;
            playerLeaveFrames[id] = leaveFrame;
            for (int i = playerLifetimes.Count - 1; i >= 0; i--)
            {
                if (playerLifetimes[i].playerId == id &&
                    playerLifetimes[i].leaveFrame == long.MaxValue)
                {
                    playerLifetimes[i].leaveFrame = leaveFrame;
                    break;
                }
            }

            var left = new MsgPlayerLeft
            {
                playerId = id,
                playerCount = System.Math.Max(0, playerCount - 1),
                leaveFrame = leaveFrame,
                serverFrame = frame
            };
            logger.Info($"Player {id} will leave at frame {leaveFrame}");
            BroadcastPlayerLeft(left);
        }

        private void BroadcastPlayerLeft(MsgPlayerLeft left)
        {
            foreach (var id in playerId)
            {
                if (players[id].session != null)
                {
                    _ = players[id].session.Send(left);
                }
            }
        }

        public void ProcessInput(MsgFrameInput msg)
        {
            if (msg == null || msg.inputs == null || msg.inputs.Length == 0 ||
                !playerId.Contains(msg.playerId) || msg.frameId < frame ||
                msg.frameId < playerJoinFrames[msg.playerId] ||
                playerLeaveFrames.ContainsKey(msg.playerId))
            {
                return;
            }

            bool lockTaken = false;
            try
            {
                _spinLock.Enter(ref lockTaken);

                if (tick2PlayerInfo.TryGetValue(msg.frameId, out var inputInfos))
                {   
                    inputInfos[msg.playerId] = msg.inputs[0];
                    
                }
                else
                {
                    PlayerInputInfo[] infos = new PlayerInputInfo[MaxPlayer];
                    tick2PlayerInfo.Add(msg.frameId,infos);
                    infos[msg.playerId] = msg.inputs[0];
                }
                //logger.Warn("[ProcessInput]Get Lock");
 
                // nextFrameOpt[msg.playerId] = new PlayerInputInfo()
                // {
                //     keyboardInput = msg.inputs[0].keyboardInput,
                //     mouseInput = msg.inputs[0].mouseInput,
                // };
            }
            finally
            {
                if (lockTaken)
                {
                    _spinLock.Exit();
                    //logger.Warn("[ProcessInput]Release Lock");
                }
            }

            // StringBuilder sb = new StringBuilder();
            // logger.Info($"Player Actions {msg.inputCount}");
            // for (int i = 0; i < msg.inputCount; i++)
            // {
            //     PlayerInputInfo inputInfo = msg.inputs[i];
            //     //sb.Append($" -> ({inputInfo?.keyboardInput}, {inputInfo?.mouseInput}) ");
            // }
            // logger.Info($"Player {playerId} input: {sb.ToString()}");
        }
        
        public void BoardCastFrameInput(MsgFrameInput infos)
        {

            foreach (var id in playerId)
            {
                if (players[id].session != null)
                {
                    _ = players[id].session.Send(infos);
                }
            }
            
            
        }
        
        public void DoExit(ClientSession clientSession)
        {
            bool find = false;
            int id = 0;
            for (int i = 0; i < players.Count; i++)
            {
                if (players[i].session == clientSession)
                {
                    id = players[i].playerId;
                    players[i] = new PlayerInfo()
                    {
                        session = null,
                        playerId = -1,
                        sessionId = -1
                    };
                    
                    find = true;
                    break;
                }
            }

            if (find)
            {
                logger.Info($"Player {id} disconnected");
                SchedulePlayerLeave(id);
            }
        }

        private void FinalizePlayerLeaves()
        {
            var leavingIds = playerLeaveFrames
                .Where(pair => pair.Value + LeaveRecipientRetentionFrames <= frame)
                .Select(pair => pair.Key)
                .ToArray();

            foreach (int id in leavingIds)
            {
                playerId.Remove(id);
                playerJoinFrames.Remove(id);
                playerLeaveFrames.Remove(id);
                players[id] = new PlayerInfo
                {
                    session = null,
                    playerId = -1,
                    sessionId = -1
                };
                playerCount--;
                logger.Info($"Player {id} left at frame {frame}");
            }

            if (playerCount == 0)
            {
                frame = 0;
                isStart = false;
                needClear = false;
                tick2PlayerInfo.Clear();
                frameHistory.Clear();
                playerLifetimes.Clear();
            }
        }

        private int FindPlayerId(ClientSession session)
        {
            for (int i = 0; i < players.Count; i++)
            {
                if (players[i].session == session)
                {
                    return players[i].playerId;
                }
            }

            return -1;
        }

        private static PlayerInputInfo CreateDefaultInput()
        {
            return new PlayerInputInfo
            {
                keyboardInput = FVector2.Zero,
                mouseInput = FVector2.Zero
            };
        }

        private static MsgFrameInput CloneFrameInput(MsgFrameInput source, long serverFrame)
        {
            var inputs = new PlayerInputInfo[MaxPlayer];
            for (int i = 0; i < MaxPlayer; i++)
            {
                var input = source.inputs[i];
                inputs[i] = new PlayerInputInfo
                {
                    keyboardInput = input.keyboardInput,
                    mouseInput = input.mouseInput
                };
            }

            return new MsgFrameInput
            {
                playerId = source.playerId,
                frameId = source.frameId,
                inputs = inputs,
                inputCount = source.inputCount,
                serverFrame = serverFrame
            };
        }

    }
}
