using System.Runtime.InteropServices;

namespace OffPlay.Engine;

public sealed class MpvException : Exception
{
    public int ErrorCode { get; }

    public MpvException(string message)
        : base(message)
    {
    }

    public MpvException(int errorCode, string message)
        : base(message)
        => ErrorCode = errorCode;
}
