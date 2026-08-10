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


        public long syncFrame = 0;
        public long receivedFrame = 0;
        List<PlayerInputInfo> acceptedPlayerInputInfos = new List<PlayerInputInfo>(10000);
        private Dictionary<long, PlayerInputInfo[]> frameInputs = new Dictionary<long, PlayerInputInfo[]>();
        private const int MaxSendFrameLead = 3;
        public long SendFrame => _gameManager?.ClientSendFrame ?? 0;
        public long BufferedFrame => receivedFrame - syncFrame;
        public long SendFrameLead => SendFrame - syncFrame;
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

            //ProcessMsgCtl();
            if (!_gameManager.hasStart)
            {
                if (connect is { IsCompletedSuccessfully: true, Result: true } && !startOnce)
                {
                     
 
                    Debug.Log($"[{ClassName}] NetworkManager Connect Success");
                    Debug.Log($"[{ClassName}] GameManage start to update");
 
                    _ = _session.StartReceiving();
                    startOnce = true;
                }
            }
            
 

        }

        public override void DoUpdate(Fix64 deltaTime)
        {
            _playerInputManager._DoUpdate(deltaTime);
            if (SendFrameLead >= MaxSendFrameLead)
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

            if (serverFrameInput.frameId < syncFrame)
            {
                return;
            }
 

            //TODO:修改成保存全部
            //syncFrame = serverFrameInput.frameId;
            receivedFrame = System.Math.Max(receivedFrame, serverFrameInput.frameId + 1);
            frameInputs[serverFrameInput.frameId] = serverFrameInput.inputs;
 
            
        }
        
        
        public PlayerInputInfo[] GetCurrentFrameInput()
        {
            //TODO:随之修改成保存全部
            int current = (int)(syncFrame);
            if (current < 0 || current >= receivedFrame)//执行超前了
            {
                // TODO:?是否有更好的写法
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
                
                Debug.LogError($"[{ClassName}] index: {current} {Thread.CurrentThread.ManagedThreadId}  {acceptedPlayerInputInfos.Count}\nError getting frame input: {e.Message}\n,s:{e.StackTrace}");
                // TODO:?是否有更好的写法
                return null;
            }
        }
        
        public void AddMsgCtl(MsgCtl msgCtl)
        {
            msgCtls.Add(msgCtl);
        }
        private void OnApplicationQuit()
        {
            Debug.Log($"[{ClassName}] NetworkManager DoDestroy");
            
            _session.Dispose();
        }

        public void StartGame(MsgStartGame msgStartGame)
        {
            syncFrame = 0;
            receivedFrame = 0; 
            _gameManager.ClientSendFrame = 0;
            acceptedPlayerInputInfos.Clear();
            frameInputs.Clear();
        }
 
    }
}
