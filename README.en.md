# NexoPC – Screen Mirroring & Remote Control

[Português](README.md) · **English**

![Windows 10 | 11](https://img.shields.io/badge/Windows-10%20%7C%2011-2776dc)
![iPhone | Android](https://img.shields.io/badge/iPhone%20%7C%20Android-browser-2776dc)
![C# .NET Framework 4](https://img.shields.io/badge/C%23-.NET%20Framework%204-512bd4)
[![License MIT](https://img.shields.io/badge/License-MIT-3fb950)](LICENSE)

![NexoPC: the PC window and the phone page](docs/img/capa-en.png)

**Control your Windows PC from your phone: music, volume, mouse, keyboard, screen and sound.** The phone only needs
its browser: nothing to install, no account. Works on iPhone and Android, over your own network.

### [⬇ Download the installer](https://github.com/rxshhz/NexoPC-Screen-Mirroring-Remote-Control/releases/latest)

> **Warning:** only phones allowed with the QR Code or the 6-digit code can control the PC, but local traffic is not
> encrypted. Use it only on networks you trust. See [Security](#security).

## Contents

[Screenshots](#screenshots) · [Features](#features) · [How it works](#how-it-works) · [Requirements](#requirements) ·
[Install](#install) · [Troubleshooting](#troubleshooting) · [Security](#security) · [Privacy](#privacy) ·
[Limitations](#limitations) · [Build](#build) · [Contributing](#contributing)

## Screenshots

### On the phone

| Player | Now playing | YT Music | PC screen | Mouse & Keyboard |
| :---: | :---: | :---: | :---: | :---: |
| <img src="docs/img/en-player.webp" alt="Player" width="170"> | <img src="docs/img/en-tocando.webp" alt="Now playing" width="170"> | <img src="docs/img/en-ytmusic.webp" alt="YT Music" width="170"> | <img src="docs/img/en-tela.webp" alt="PC screen" width="170"> | <img src="docs/img/en-mouse.webp" alt="Mouse & Keyboard" width="170"> |

### On the PC

| Connect with a QR Code | How to use |
| :---: | :---: |
| <img src="docs/img/en-conectar.webp" alt="Connect with a QR Code" width="420"> | <img src="docs/img/en-como-usar.webp" alt="How to use" width="420"> |

| Streaming | Preferences |
| :---: | :---: |
| <img src="docs/img/en-transmissao.webp" alt="Streaming" width="420"> | <img src="docs/img/en-preferencias.webp" alt="Preferences" width="420"> |

| Installer in English and Portuguese | Installation options |
| :---: | :---: |
| <img src="docs/img/en-instalador.webp" alt="Installer in English and Portuguese" width="420"> | <img src="docs/img/en-instalador-opcoes.webp" alt="Installation options" width="420"> |

Songs, addresses and codes in the images are samples.

## Features

- **Player:** what is playing on Windows, with cover art and progress, volume and mute.
- **YT Music:** search, home, library, queue and likes from YouTube Music open on the PC (needs the extension).
- **Screen:** mirroring with zoom, direct touch or touchpad, plus the PC sound on your phone.
- **Mouse and keyboard:** touchpad with gestures, live typing and special keys.
- **Power:** shut down the PC with a countdown you can cancel, or turn off just the monitor.
- **English and Portuguese:** PC app, phone page, installer and manual.

## How it works

The PC is the server: your phone opens a page served by your own PC, over your own network. There is no project server
in between.

```mermaid
flowchart LR
  C["Phone<br/>browser"] <-->|"Home Wi-Fi or Tailscale<br/>port 8765"| N["NexoPC<br/>on Windows"]
  N --> W["Music, volume, mouse,<br/>keyboard, screen, sound"]
  N <-->|"inside the PC only"| E["Chrome or Edge<br/>extension"]
  E <--> Y["YouTube Music<br/>open on the PC"]
```

## Requirements

- Windows 10 or 11 (developed on Windows 10).
- A phone on the same network with an up-to-date browser (Safari on iPhone; Chrome or Samsung Internet on Android).
- For the YT Music tab: Chrome or Edge 111 or newer on the PC.

## Install

1. Download `NexoPC-Setup.exe` from the [Releases page](https://github.com/rxshhz/NexoPC-Screen-Mirroring-Remote-Control/releases/latest) and run it, or
   [build it yourself](#build).
2. SmartScreen may warn you because the file is **not code-signed**. Only continue if it came from this repository
   or you built it: **More info** > **Run anyway**.
3. Choose **English** or **Português** on the first screen. You can switch later in the app.
4. Keep the Windows Firewall option on. It opens port 8765 to the local network and Tailscale only.
5. Point your phone camera at the QR Code in the **Connect** tab. If you type the address instead, the page asks for
   the 6-digit code shown in the same tab.

For YouTube Music, click **Copy extension folder** in the **How to use** tab of the NexoPC window. Then open
`chrome://extensions` (or `edge://extensions`), turn on developer mode, choose **Load unpacked**, paste with
Ctrl+V and confirm. Always use the installed folder: the one in this repository does not have your PC's password.

To use it away from home, install [Tailscale](https://tailscale.com/download) on both devices. Do not forward port
8765 on your router.

The full [manual](manual.html) is in English and Portuguese. GitHub shows its source: with the app open, use
**How to use** > **Open full manual** in the PC window.

## Troubleshooting

| What happens | What to do |
| --- | --- |
| The page does not open on the phone | Check that both are on the same Wi-Fi (not a guest network) and that the app is running near the Windows clock. Run the installer again with the firewall option on. |
| The phone asks for a code | Scan the QR Code on the **Connect** tab, or type the 6-digit code shown there. |
| It stopped opening after a few days | The router may have changed the PC address. Scan the QR Code again. |
| "Extension disconnected" on the YT Music tab | Check that the extension is on and reload the YouTube Music page (F5). |
| Sound drops out | Choose **Standard** quality or move closer to the router. |
| The mouse does not work in one window | Windows protects administrator windows. Click another window on the PC. |

## Security

- Only phones paired with the QR Code or the 6-digit code can control the PC. **Disconnect all** revokes them all.
  The QR Code carries your key: do not share it.
- Local traffic is plain HTTP, **not encrypted**. Someone able to capture it could read it and copy the key. Do not
  use it on public networks or type passwords from the phone. Traffic over Tailscale is encrypted.
- Mouse and keyboard, screen, sound and shutdown can each be turned off on the PC.

See [SECURITY.md](SECURITY.md) (in Portuguese) to report a vulnerability.

## Privacy

No project server, account, ads or telemetry. What goes out to the internet: the current title and artist, sent to
Apple's public iTunes search to find the cover; the covers themselves, from Apple and YouTube; and your own use of
YouTube Music on the PC.

## Limitations

- The PC must be on, with the app running. NexoPC cannot turn on a PC that is off.
- The lock screen, admin prompts (UAC) and administrator windows cannot be controlled.
- **Safari on iPhone:** full screen is simulated by the page, and sound only starts after a tap.
- **Android:** the system may close the browser in the background and stop the sound.
- YouTube Music has no public API. If the site changes, the YT Music tab may stop until the extension is fixed.

## Build

No Visual Studio needed, the .NET Framework 4 C# compiler ships with Windows.

```powershell
powershell -ExecutionPolicy Bypass -File build-installer.ps1
```

This creates `dist\NexoPC.exe` and `dist\NexoPC-Setup.exe`. To run without installing, use `build.bat`.

## Contributing

Found a bug or have an idea? Open an [issue](https://github.com/rxshhz/NexoPC-Screen-Mirroring-Remote-Control/issues) with your NexoPC and Windows versions, phone, browser and the
steps to reproduce it. **Never post** your QR Code, `config.js` or `config.ini`: they give access to your PC.

## License

[MIT](LICENSE). Independent project, **not affiliated with or endorsed by Google, YouTube, Apple or Samsung**.
