# BlockPeerList for SwiftlyS2

BlockPeerList drops outgoing `svc_PeerList` messages on CS2 servers. Fixes a crash exploit.

Based on [Nukoooo's BlockPeerList](https://github.com/Nukoooo/BlockPeerList).

## Build and install

1. Run `dotnet publish -c Release` with the .NET 10 SDK or a newer SDK.
2. Extract the `BlockPeerList` directory from `build/BlockPeerList.zip` into
   `game/csgo/addons/swiftlys2/plugins/` on an x64 Windows or Linux CS2 server.
   Keep `resources/gamedata/signatures.jsonc` alongside the plugin DLL under
   the `BlockPeerList` directory.
3. Load the plugin and check the server log for
   `Blocking outgoing svc_PeerList messages.`