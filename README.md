# 1M1K

One Mouse, One Keyboard.

## Design requirements

Choose the controlling PC and the receiving PC during pairing. Installation order does not set either role. Support changing roles and selecting the shared monitor independently of the Windows primary display. Preserve extended desktop settings and leave other monitors alone. Switch only between configured inputs. Require authenticated local pairing and a local return hotkey.

## Windows preview

Use two Windows 11 x64 PCs on the same trusted private IPv4 subnet. Connect their video outputs to different inputs of one DDC/CI display. Enable DDC/CI in its menu. Verify the physical input button works before testing. Do not expose the listener to the Internet.

1. Open 1M1K on both PCs. Select Main PC where your mouse and keyboard are connected and Alt PC on the other. Either machine can be installed first.
2. Choose the shared monitor. While viewing the local PC on it, click Assign active input to this PC. DDC reports the visible port, not the cable owner. Confirm the port against the cable. Save setup locally. Alt may leave the Main port blank.
3. On Main, select both Main and Alt inputs. Check the Alt port against the value saved on Alt. The ports must differ. Rescan while viewing Main before connecting. The monitor role is independent of the Windows primary display. Setup does not switch the monitor.
4. Pick the local network adapter. On each PC enter the opposite address and fingerprint. Verify directly on both screens. Fingerprints change on relaunch.
5. Click Allow once on Alt, then Connect on Main within 90 seconds. Alt listens on the selected local address on TCP port 38762 for one connection. Do not approve untrusted peers.
6. Press Alt+X to switch. Keep the Main window focused. Alt+X or Escape returns and ends the session. Loss of focus or connection also ends sharing. To reconnect repeat step 5.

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
