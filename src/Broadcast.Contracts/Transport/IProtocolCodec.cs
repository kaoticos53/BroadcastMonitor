namespace Broadcast.Contracts;

public interface IProtocolCodec<TMessage>
{
    ReadOnlyMemory<byte> Encode(TMessage message);
    bool TryDecode(ref ReadOnlyMemory<byte> buffer, out TMessage? message);
}
