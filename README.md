# 1M1K

One Mouse, One Keyboard.

## Design requirements

Choose the controlling PC and the receiving PC during pairing. Installation order does not set either role. Support changing roles and selecting the shared monitor independently of the Windows primary display. Preserve extended desktop settings and leave other monitors alone. Switch only between configured inputs. Require authenticated local pairing and a local return hotkey.

## Windows preview

Use two Windows 11 x64 PCs on the same trusted private IPv4 subnet. Connect their video outputs to different inputs of one DDC/CI display. Enable DDC/CI in its menu. Verify the physical input button works before testing. Do not expose the listener to the Internet.

1. Open the app on both PCs. Choose Controller on the PC with your keyboard and mouse, Receiver on the other.
2. Pick each local network adapter. Enter the opposite PC’s address and session fingerprint on each. Verify fingerprints directly on the two screens before granting control. They change on relaunch.
3. On Controller, pick the uniquely named shared display and the input cabled to Receiver. The current source is the return source. Avoid duplicate monitor models.
4. Click Allow once on Receiver, then Connect on Controller within 90 seconds. The receiver listens on the chosen local address on TCP port 38762 for one connection. If blocked, check private network firewall permissions. Never allow untrusted peers.
5. Press Alt+X to switch. Keep the controller window focused. Alt+X or Escape returns and ends the session. Loss of focus or connection also ends sharing. To reconnect repeat step 4.

## Limits

The link uses mutually authenticated TLS 1.3 with manually verified session certificate fingerprints. The app does not log input or save a pairing database. Use only between trusted PCs. An authorized controller can interact with the receiver’s normal desktop. Keep both sessions unlocked and avoid sensitive prompts. Windows security shortcuts, elevated apps, games and absolute input devices may not work. Relative motion uses Windows input injection and is not hardware passthrough.

The app does not change Windows display topology. Some displays disconnect an inactive video port or stop responding to DDC. In that case use the monitor’s physical source button to return. A successful DDC command does not guarantee a visible signal. Hardware switching and two-PC behavior need validation on each setup.

## Development

Build using the .NET 10 SDK on Windows x64. Run the local loopback check before connecting real machines.

```powershell
dotnet build -c Release
dotnet bin/Release/net10.0-windows/OneMouse.dll --check
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=None
```

The repository allowlist intentionally excludes builds, traces, keys, settings and new files until individually reviewed.

## Installer

Download [Setup for Windows 11 x64](https://github.com/hashwindofficial/1M1K/releases/download/v0.1.0-preview/1M1K-Setup-win-x64.exe) on both PCs, or use the standalone executable from [Releases](https://github.com/hashwindofficial/1M1K/releases). Both builds are unsigned previews. The installer includes the runtime and pairing guide. To rebuild, place Setup.iss and README.md beside the published OneMouse.exe and compile Setup.iss with Inno Setup 6.
