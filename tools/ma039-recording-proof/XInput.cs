using System.Net.Sockets;

/// <summary>Real key and mouse events for an X server on a local socket (Xvfb), through its XTEST extension: the
/// events reach the game the way a keyboard's do. Raw protocol, because no XTEST library is installed here.</summary>
internal sealed class XInput : IDisposable
{
    private readonly Socket _socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    private readonly byte _xtest;
    public XInput(string display)
    {
        _socket.Connect(new UnixDomainSocketEndPoint("/tmp/.X11-unix/X" + display.TrimStart(':').Split('.')[0]));
        _socket.Send([(byte)'l', 0, 11, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        var head = Read(8);
        if (head[0] != 1) throw new IOException("X refused the connection");
        Read(BitConverter.ToUInt16(head, 6) * 4);
        _socket.Send([98, 0, 4, 0, 5, 0, 0, 0, (byte)'X', (byte)'T', (byte)'E', (byte)'S', (byte)'T', 0, 0, 0]);
        var reply = Read(32);
        if (reply[8] == 0) throw new IOException("no XTEST");
        _xtest = reply[9];
        _socket.Send([42, 1, 3, 0, 1, 0, 0, 0, 0, 0, 0, 0]);   // SetInputFocus PointerRoot: no window manager here
    }
    private byte[] Read(int count)
    {
        var bytes = new byte[count];
        for (int at = 0; at < count;) at += _socket.Receive(bytes, at, count - at, SocketFlags.None);
        return bytes;
    }
    private void Fake(byte type, byte detail, short x = 0, short y = 0)
    {
        var b = new byte[36];
        b[0] = _xtest; b[1] = 2; b[2] = 9; b[4] = type; b[5] = detail;
        BitConverter.GetBytes(x).CopyTo(b, 24); BitConverter.GetBytes(y).CopyTo(b, 26);
        _socket.Send(b);
    }
    public void Key(byte code, bool down) => Fake(down ? (byte)2 : (byte)3, code);
    public void Button(byte button, bool down) => Fake(down ? (byte)4 : (byte)5, button);
    public void Move(float x, float y) => Fake(6, 0, (short)x, (short)y);
    public void Dispose() => _socket.Dispose();
}
