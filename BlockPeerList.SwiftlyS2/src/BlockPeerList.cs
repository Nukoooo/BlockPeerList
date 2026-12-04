using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Memory;
using SwiftlyS2.Shared.Plugins;

namespace BlockPeerList;

[PluginMetadata(
    Id = "BlockPeerList",
    Version = "1.0.0",
    Name = "BlockPeerList",
    Author = "Nukoooo",
    Description = "Blocks outgoing peer lists on CS2 servers.")]
public sealed class BlockPeerList(ISwiftlyCore core) : BasePlugin(core)
{
    private const string SendSignature = "CNetChan::SendNetMessage";
    private const ushort PeerListMessageId = 60;
    private const int ChannelVTableSlotsToCheck = 64;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte SendNetMessage(nint channel, nint message, sbyte bufferType);

    private IUnmanagedFunction<SendNetMessage>? _sendNetMessage;
    private Guid _hookId;

    public override unsafe void Load(bool hotReload)
    {
        if (!(OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) ||
            RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            throw new PlatformNotSupportedException("BlockPeerList requires an x64 Windows or Linux CS2 server.");
        }

        if (!Core.GameData.TryGetSignature(SendSignature, out var address) || address == 0)
        {
            throw new InvalidOperationException($"Could not resolve {SendSignature}. Peer lists are still allowed.");
        }

        var vtable = Core.Memory.GetVTableAddress(Library.NetworkSystem, "CNetChan");
        if (vtable is null or 0 ||
            !new ReadOnlySpan<nint>((void*)vtable.Value, ChannelVTableSlotsToCheck).Contains(address))
        {
            throw new InvalidOperationException($"Could not verify {SendSignature} against the CNetChan vtable. Peer lists are still allowed.");
        }

        var sendNetMessage = Core.Memory.GetUnmanagedFunctionByAddress<SendNetMessage>(address);
        _hookId = sendNetMessage.AddHook(next => (channel, message, bufferType) =>
        {
            if (message != 0 && GetMessageId(message) == PeerListMessageId)
            {
                return 1;
            }

            return next()(channel, message, bufferType);
        });

        _sendNetMessage = sendNetMessage;
        Core.Logger.LogInformation("Blocking outgoing svc_PeerList messages.");
    }

    public override void Unload()
    {
        _sendNetMessage?.RemoveHook(_hookId);
        _sendNetMessage = null;
    }

    private static unsafe ushort GetMessageId(nint message)
    {
        // CNetMessage::GetMessageId comes after the destructor and four methods.
        // The Linux ABI uses an extra slot for the destructor.
        var slot = OperatingSystem.IsWindows() ? 5 : 6;
        var vtable = *(nint**)message;
        var getMessageId = (delegate* unmanaged[Cdecl]<nint, ushort>)vtable[slot];
        return getMessageId(message);
    }
}
