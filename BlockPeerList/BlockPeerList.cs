using System;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Sharp.Shared;
using Sharp.Shared.Enums;
using Sharp.Shared.Hooks;

namespace BlockPeerList;

public sealed unsafe class BlockPeerList : IModSharpModule
{
    public string DisplayName   => "BlockPeerList";
    public string DisplayAuthor => "Nukoooo";

    private static readonly int GetNetMessageOffset = OperatingSystem.IsWindows() ? 0x18 : 0x20;

    private const int MessageIdOffset = 0x18;

    private static nint s_trampoline;

    private readonly ILogger<BlockPeerList> _logger;
    private readonly IDetourHook            _hook;

    public BlockPeerList(ISharedSystem  sharedSystem,
                         string         dllPath,
                         string         sharpPath,
                         Version        version,
                         IConfiguration configuration,
                         bool           hotReload)
    {
        _logger = sharedSystem.GetLoggerFactory().CreateLogger<BlockPeerList>();
        _hook   = sharedSystem.GetHookManager().CreateDetourHook();
    }

    public bool Init()
    {
        try
        {
            _hook.Prepare("INetChannel::SendNetMessage",
                          (nint) (delegate* unmanaged<nint, nint, int, byte>) &SendNetMessage);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Could not resolve INetChannel::SendNetMessage from gamedata; nothing is blocked");

            return false;
        }

        if (!_hook.Install())
        {
            _logger.LogError("Failed to detour CNetChan::SendNetMessage; nothing is blocked");

            return false;
        }

        s_trampoline = _hook.Trampoline;

        _logger.LogInformation("Detoured CNetChan::SendNetMessage; svc_PeerList is dropped");

        return true;
    }

    public void Shutdown()
    {
        _hook.Uninstall();
        _hook.Dispose();
    }

    [UnmanagedCallersOnly]
    private static byte SendNetMessage(nint channel, nint message, int bufType)
    {
        if (message != 0 && GetMessageId(message) == (int) ProtobufNetMessageType.svc_PeerList)
        {
            return 1;
        }

        return ((delegate* unmanaged<nint, nint, int, byte>) s_trampoline)(channel, message, bufType);
    }

    private static int GetMessageId(nint message)
    {
        var vtable = *(nint*) message;
        var info   = ((delegate* unmanaged<nint, nint>) *(nint*) (vtable + GetNetMessageOffset))(message);

        return info == 0 ? -1 : *(int*) (info + MessageIdOffset);
    }
}
