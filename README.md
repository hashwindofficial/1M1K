# C2K OneBridge

One Mouse, One Keyboard.

### Setup in 0.4.1

Confirm the device name before saving. It defaults to the Windows computer name and is visible during local discovery. Rename changes the app alias only. Select the shared screen on each PC. On Alt, confirm the actual input socket. Main can choose **From Alt PC** to learn that port after approval. A paired session compares model names and HDMI or DisplayPort types. Identical models and multiple sockets need manual confirmation. The active input can belong to either PC.

Keyboard and mouse sharing are standard. Text clipboard sync defaults off and requires both PCs to opt in. Switching sends the current plain text from Main to Alt. New plain text copies then replace the clipboard on the other PC until the session ends. Avoid copying passwords or sensitive text while enabled. Files, images and text over 8 KiB are excluded. Changes are event driven. No clipboard history is stored by C2K OneBridge.

Minimize to the notification area for idle listening. Minimizing during active capture returns control to Main. Use Alt+X to switch again.


## Design requirements

Choose the controlling PC and the receiving PC during pairing. Installation order does not set either role. Support changing roles and selecting the shared monitor independently of the Windows primary display. Preserve extended desktop settings and leave other monitors alone. Switch only between configured inputs. Require authenticated local pairing and a local return hotkey.

## Windows preview

Use two Windows 11 x64 PCs on the same trusted private IPv4 subnet. Connect their video outputs to different inputs of one DDC/CI display. Enable DDC/CI in its menu. Verify the physical input button works before testing. Do not expose the listener to the Internet.

1. Use this version on both PCs. Give each a short nickname. Choose Main on the PC with the keyboard and mouse and Alt on the other. Either can be installed first.
2. Select the same shared display on both. Check the cable labels because the detected active input may belong to either PC. Set both ports on Main and the Alt port on Alt. Leave Windows in extended mode if desired. Click Save & continue. Open at sign-in is optional.
3. On Main, refresh nearby devices and select the Alt nickname. Press Connect. Compare the six digits on both screens. Only click Accept on Alt for your own matching request. This grants persistent control of your normal desktop. Never accept based on the name alone.
4. Press Alt+X on Main to switch. Keep the Main app focused. Press Alt+X again or Escape on Main to return. The app releases held inputs and disconnects when control ends. The saved pair remains ready for the next switch.
5. Use Stop on Alt to pause listening, or Forget device on either PC to revoke trust locally. To pair again, forget the old pairing on both. Close both app windows before upgrading.

## Network and privacy

Use a trusted private IPv4 LAN. Discovery uses UDP port 38762 on the local subnet. TCP on the same port carries TLS 1.3. If Windows prompts, restrict network permission to private networks. Do not forward ports. Wi-Fi isolation, VPN adapters or multiple network interfaces may block discovery. The app automatically selects one local adapter.

Alt replies to local discovery requests with its chosen name and public certificate identifier. The first pairing compares a short code bound to both certificates and fresh random values. Later connections check both saved certificate identifiers. The key is kept in the current user's Windows certificate store. Setup and public pairing metadata stay under LocalAppData. The app does not log keystrokes. This is an experimental pairing implementation without an independent security review.

Idle devices retain trust without maintaining an input stream. Alt waits for local requests. Main searches when requested or when switching. Heartbeats and foreground raw input are used only for an active session. Automatic sign-in launch starts the visible app, never automatic control.

## Limits

Use only between trusted PCs. An authorized controller can interact with the receiver’s normal desktop. Keep both sessions unlocked and avoid sensitive prompts. Windows security shortcuts, elevated apps, games and absolute input devices may not work. Relative motion uses Windows input injection and is not hardware passthrough.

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

First pairing allows five minutes to compare the codes. Only accept on Alt when both codes match. If the countdown expires, reconnect from Main for a fresh code.

Download [Setup for Windows 11 x64](https://github.com/hashwindofficial/1M1K/releases/download/v0.4.1-preview/1M1K-Setup-win-x64.exe) on both PCs, or use the standalone executable from [Releases](https://github.com/hashwindofficial/1M1K/releases). Both builds are unsigned previews. The installer includes the runtime and pairing guide. To rebuild, place Setup.iss and README.md beside the published OneMouse.exe and compile Setup.iss with Inno Setup 6.

Use Update on either PC to check GitHub for new releases, including previews. After confirmation the app checks the installer against the GitHub SHA-256 digest before starting setup. No background checks run.

Minimize to hide C2K OneBridge in the Windows notification area. Double-click the tray icon to reopen, or right-click for Open and Exit. Alt+X remains available while paired. Main opens during input sharing for foreground capture. Closing the window exits.

On Alt, enable the native shared display option in Edit setup for two mirrored monitors or a single active shared display. The app requests the highest advertised progressive refresh rate at native resolution. When sharing starts Windows temporarily selects its external display. If the model differs, C2K OneBridge tries to restore the previous layout. Return or disconnect restores the previous layout. After an unexpected process exit, use Windows + P and choose Duplicate. Setup caches display choices locally and verifies Main before use.

Consecutive pending mouse deltas are combined before transmission. Movement waiting more than 16 ms without a fresh sample is skipped. Buttons and keys stay ordered. TCP can still retransmit data already sent. Local --check timing excludes hardware, Wi-Fi, Windows input injection and rendering.

Input reception runs independently of window painting. The sender batches only events already available, without waiting. The receiver merges adjacent motion within each read and keeps button and keyboard transitions ordered.

After switching in Duplicate mode and on return, C2K OneBridge checks each active target on the shared source and requests the highest progressive refresh Windows lists at the current resolution and color depth. Unrelated extended displays retain their modes. Windows must validate the request first. No recurring idle checks.
