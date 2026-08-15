using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FixMath.NET;
using FS.CORE;
using FS.Logic;
using FS.Model;
using FS.Network;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FS.Manager
{
    public class NetworkManager:MonoBaseManager
    {
        private string ClassName = "";
        private static NetworkManager _instance;
        public static NetworkManager Instance => _instance;
        private GameManager _gameManager;
        private Session _session;
 
        private Task<bool> connect;
 
        private List<MsgCtl> msgCtls = new List<MsgCtl>();
        private bool startOnce = false;
        [NonSerialized]
        public long sendedPacket=0, receivedPacket=0;
        
        private FSPlayerInputManager _playerInputManager;
        private MsgFrameInput msgFrameInput;
        private bool isLeaving;


        public long syncFrame = 0;
        public long receivedFrame = 0;
        List<PlayerInputInfo> acceptedPlayerInputInfos = new List<PlayerInputInfo>(10000);
        private Dictionary<long, PlayerInputInfo[]> frameInputs = new Dictionary<long, PlayerInputInfo[]>();
        private readonly object frameInputLock = new object();
        private const int MaxSendFrameLead = 3;
        public const int ServerFrameDelay = 3;
        public long ServerFrame { get; private set; }
        public long SendFrame => _gameManager?.ClientSendFrame ?? 0;
        public long BufferedFrame => System.Math.Max(0, receivedFrame - syncFrame);
        public long SendFrameLead => SendFrame - ServerFrame;
        public long ExecutionTargetFrame => System.Math.Max(0, ServerFrame - ServerFrameDelay);
        public long ExecutionBacklog => System.Math.Max(0, ExecutionTargetFrame - syncFrame);
        public bool IsLeaving => isLeaving;
        public override void DoAwake()
        {
            
            _instance = this;

            msgFrameInput = new MsgFrameInput();
            ClassName = GetType().FullName;
            Debug.Log($"[{ClassName}] Awake");
        }
 
        public override void DoStart()
        {
            _gameManager = GameManager.Instance;
            _playerInputManager = FSPlayerInputManager.Instance;
            Debug.Log($"[{ClassName}] Start");
            _session = new Session();
            connect = _session.Connect();

 
        }


        // public void Send(ISendable messageFormater)
        // {
        //     var message = MessageFactory.CreateMessage(messageFormater);
        //     _session.Send(message);
        // }

        public void Update()
        {
            if (_gameManager != null && _gameManager.hasStart &&
                Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            {
                LeaveGame();
            }

            //ProcessMsgCtl();
            if (!_gameManager.hasStart)
            {
                if (connect is { IsCompletedSuccessfully: true, Result: true } && !startOnce)
                {
                     
 
                    Debug.Log($"[{ClassName}] NetworkManager Connect Success");
                    Debug.Log($"[{ClassName}] GameManage start to update");
 
                    _ = _session.StartReceiving();
                    _ = _session.Send(new MsgJoinGame());
                    startOnce = true;
                }
            }
            
 

        }

        public override void DoUpdate(Fix64 deltaTime)
        {
            if (!_gameManager.hasStart || isLeaving)
            {
                return;
            }

            _playerInputManager._DoUpdate(deltaTime);
            if (SendFrameLead > MaxSendFrameLead)
            {
                return;
            }

            PlayerInputInfo  currentFrameInfo = _playerInputManager.GetCurrentFrameInfo(out int inputCount);
            long frameId = _gameManager.ClientSendFrame;
            var frameInput = new MsgFrameInput(_gameManager.PlayerId, frameId, currentFrameInfo, inputCount);
            _ = _session.Send(frameInput);
            _gameManager.ClientSendFrame = frameId + 1;
        }

        private void ProcessMsgCtl()
        {
            if (msgCtls.Count != 0)
            {
                foreach (MsgCtl ctl in msgCtls)
                {
                    switch (ctl.CtlType)
                    {
                        case NetworkCtlType.SYN:
                            Debug.Log($"[{ClassName}] Rececive message SYN-- start game");
                            _gameManager.hasStart = true;
                            break;
                        default:
                            break;
                    }
                }
                msgCtls.Clear();
            }

        }

        public void PushMsgFrameInput(MsgFrameInput serverFrameInput)
        {
            if (serverFrameInput == null || serverFrameInput.inputs == null)
            {
                return;
            }

            lock (frameInputLock)
            {
                ServerFrame = System.Math.Max(ServerFrame,
                    System.Math.Max(serverFrameInput.serverFrame, serverFrameInput.frameId + 1));
                if (serverFrameInput.frameId < syncFrame)
                {
                    return;
                }

                receivedFrame = System.Math.Max(receivedFrame, serverFrameInput.frameId + 1);
                frameInputs[serverFrameInput.frameId] = serverFrameInput.inputs;
            }
 
            
        }
        
        
        public PlayerInputInfo[] GetCurrentFrameInput()
        {
            lock (frameInputLock)
            {
                if (syncFrame >= ExecutionTargetFrame || syncFrame >= receivedFrame)
                {
                    return null;
                }

                try
                {
                    if (!frameInputs.TryGetValue(syncFrame, out var inputs))
                    {
                        return null;
                    }

                    frameInputs.Remove(syncFrame);
                    syncFrame++;
                    return inputs;
                }
                catch (Exception e)
                {
                    Debug.LogError($"[{ClassName}] frame: {syncFrame} {Thread.CurrentThread.ManagedThreadId}\nError getting frame input: {e.Message}\n,s:{e.StackTrace}");
                    return null;
                }
            }
        }
        
        public void AddMsgCtl(MsgCtl msgCtl)
        {
            msgCtls.Add(msgCtl);
        }
        private void OnApplicationQuit()
        {
            Debug.Log($"[{ClassName}] NetworkManager DoDestroy");
            LeaveGame();
            _session.Dispose();
        }

        public void LeaveGame()
        {
            if (!_gameManager.hasStart || isLeaving || _session == null)
            {
                return;
            }

            isLeaving = true;
            _ = _session.Send(new MsgLeaveGame());
        }

        public void CompleteLeave()
        {
            _session?.Dispose();
        }

        public void StartGame(MsgStartGame msgStartGame)
        {
            ResetFrameState(0, 0);
        }

        public void JoinGame(MsgJoinGameAck joinGameAck)
        {
            long ownJoinFrame = joinGameAck.serverFrame;
            if (joinGameAck.playerIds != null && joinGameAck.playerJoinFrames != null)
            {
                for (int i = 0; i < joinGameAck.playerIds.Length && i < joinGameAck.playerJoinFrames.Length; i++)
                {
                    if (joinGameAck.playerIds[i] == joinGameAck.playerId)
                    {
                        ownJoinFrame = joinGameAck.playerJoinFrames[i];
                    }
                }
            }

            ResetFrameState(joinGameAck.serverFrame,
                System.Math.Max(joinGameAck.serverFrame, ownJoinFrame));
        }

        public void UpdateServerFrame(long serverFrame)
        {
            lock (frameInputLock)
            {
                ServerFrame = System.Math.Max(ServerFrame, serverFrame);
            }
        }

        private void ResetFrameState(long serverFrame, long sendFrame)
        {
            lock (frameInputLock)
            {
                syncFrame = 0;
                receivedFrame = 0;
                ServerFrame = serverFrame;
                isLeaving = false;
                _gameManager.ClientSendFrame = sendFrame;
                acceptedPlayerInputInfos.Clear();
                frameInputs.Clear();
            }
        }
 
    }
}
