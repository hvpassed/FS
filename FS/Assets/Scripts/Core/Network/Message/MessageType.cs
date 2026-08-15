namespace FS.Network
{
    public enum MessageType:int
    {
        NULL=0,
        CTL,
        StartGame,
        FrameInput,
        JoinGame,
        JoinGameAck,
        PlayerJoined,
        LeaveGame,
        PlayerLeft,
        UNKNOWN,
    }
}
