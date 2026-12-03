using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using Microsoft.Extensions.Logging;

namespace BlockPeerList;

public sealed unsafe class BlockPeerList : BasePlugin
{
    public override string ModuleName        => "BlockPeerList";
    public override string ModuleVersion     => "1.0.0";
    public override string ModuleAuthor      => "Nukoooo";
    public override string ModuleDescription => "Drops svc_PeerList so clients accept no P2P voice sessions";

    private const string WindowsSignature = "40 53 48 83 EC ? 48 89 6C 24 ? 48 8D 99 ? ? ? ? 48 89 7C 24 ? 41 0F B6 E8";
    private const string LinuxSignature   = "55 48 89 E5 41 57 41 89 D7 41 56 4C 8D B7";

    private const int SvcPeerList = 60;

    private const int MaxVTableSlots = 128;

    private static readonly int GetNetMessageOffset = OperatingSystem.IsWindows() ? 0x18 : 0x20;

    private const int MessageIdOffset = 0x18;

    private static nint  s_original;
    private static nint* s_slot;

    public override void Load(bool hotReload)
    {
        var module = Path.Join(Server.GameDirectory,
                               Constants.RootBinaryPath,
                               $"{Constants.ModulePrefix}networksystem{Constants.ModuleSuffix}");

        var function = NativeAPI.FindSignature(module, OperatingSystem.IsWindows() ? WindowsSignature : LinuxSignature);

        if (function == 0)
        {
            Logger.LogError("Could not find CNetChan::SendNetMessage, the signature is outdated; nothing is blocked");

            return;
        }

        var vtable = NativeAPI.FindVirtualTable(module, "CNetChan");

        if (vtable == 0)
        {
            Logger.LogError("Could not find the CNetChan vtable; nothing is blocked");

            return;
        }

        var slot = FindSlot((nint*) vtable, function);

        if (slot == null)
        {
            Logger.LogError("CNetChan::SendNetMessage is not in the CNetChan vtable; nothing is blocked");

            return;
        }

        if (!Install(slot))
        {
            Logger.LogError("Could not write to the CNetChan vtable; nothing is blocked");

            return;
        }

        Logger.LogInformation("Swapped CNetChan::SendNetMessage (vtable slot {Slot}); svc_PeerList is dropped",
                              slot - (nint*) vtable);
    }

    public override void Unload(bool hotReload)
    {
        if (!Uninstall())
        {
            Logger.LogError("Could not restore CNetChan::SendNetMessage; the server will crash once this plugin is unloaded");
        }
    }

    private static nint* FindSlot(nint* vtable, nint function)
    {
        for (var i = 0; i < MaxVTableSlots; i++)
        {
            if (vtable[i] == function)
            {
                return vtable + i;
            }
        }

        return null;
    }

    private static bool Install(nint* slot)
    {
        s_original = *slot;

        if (!WriteSlot(slot, (nint) (delegate* unmanaged<nint, nint, int, byte>) &SendNetMessage))
        {
            return false;
        }

        s_slot = slot;

        return true;
    }

    private static bool Uninstall()
    {
        var slot = s_slot;

        if (slot == null)
        {
            return true;
        }

        if (*slot != (nint) (delegate* unmanaged<nint, nint, int, byte>) &SendNetMessage
            || !WriteSlot(slot, s_original))
        {
            return false;
        }

        s_slot = null;

        return true;
    }

    [UnmanagedCallersOnly]
    private static byte SendNetMessage(nint channel, nint message, int bufType)
    {
        if (message != 0 && GetMessageId(message) == SvcPeerList)
        {
            return 1;
        }

        return ((delegate* unmanaged<nint, nint, int, byte>) s_original)(channel, message, bufType);
    }

    private static int GetMessageId(nint message)
    {
        var vtable = *(nint*) message;
        var info   = ((delegate* unmanaged<nint, nint>) *(nint*) (vtable + GetNetMessageOffset))(message);

        return info == 0 ? -1 : *(int*) (info + MessageIdOffset);
    }

    private const uint PageReadWrite = 0x04;

    private const int ProtRead  = 1;
    private const int ProtWrite = 2;
    private const int ProtExec  = 4;

    private static bool WriteSlot(nint* slot, nint value)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!VirtualProtect(slot, (nuint) sizeof(nint), PageReadWrite, out var oldProtection))
            {
                return false;
            }

            *slot = value;

            VirtualProtect(slot, (nuint) sizeof(nint), oldProtection, out _);

            return true;
        }

        var pageSize   = (nuint) Environment.SystemPageSize;
        var page       = (nint) ((nuint) slot & ~(pageSize - 1));
        var protection = GetProtection((nuint) slot);

        if (mprotect(page, pageSize, protection | ProtWrite) != 0)
        {
            return false;
        }

        *slot = value;

        mprotect(page, pageSize, protection);

        return true;
    }

    private static int GetProtection(nuint address)
    {
        foreach (var line in File.ReadLines("/proc/self/maps"))
        {
            var dash  = line.IndexOf('-');
            var space = line.IndexOf(' ');

            if (dash < 0 || space < dash + 1 || line.Length < space + 4
                || !ulong.TryParse(line.AsSpan(0, dash), NumberStyles.HexNumber, null, out var start)
                || !ulong.TryParse(line.AsSpan(dash + 1, space - dash - 1), NumberStyles.HexNumber, null, out var end)
                || address < start
                || address >= end)
            {
                continue;
            }

            return (line[space + 1] == 'r' ? ProtRead : 0)
                   | (line[space + 2] == 'w' ? ProtWrite : 0)
                   | (line[space + 3] == 'x' ? ProtExec : 0);
        }

        return ProtRead;
    }

    [DllImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool VirtualProtect(void* address, nuint size, uint newProtection, out uint oldProtection);

    [DllImport("libc.so.6", SetLastError = true)]
    private static extern int mprotect(nint address, nuint length, int protection);

}
