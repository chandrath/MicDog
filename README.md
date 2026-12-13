<div align="center">
  <img src="src/MicDog-Win/Assets/Icons/Status/status_ready.png" alt="MicDog Logo" width="84" />
  <h1>MicDog</h1>
  <p><strong>The no-BS global microphone mute switch &amp; Dynamic Island-style usage watchdog for Windows.</strong><br/>Mute all wired, USB, and Bluetooth mics with one hotkey, guard access per app with Dog Mode, and see exactly which app is using your mic in a sleek floating overlay.</p>

  <p>
    <a href="https://github.com/chandrath/MicDog/releases/latest">
      <img src="https://img.shields.io/github/v/release/chandrath/MicDog?style=flat-square&color=38BDF8" alt="Latest Release" />
    </a>
    <img src="https://img.shields.io/badge/Platform-Windows%2011-0078D6?style=flat-square" alt="Windows 11" />
    <img src="https://img.shields.io/badge/Stack-Native%20WPF%20%2B%20WASAPI-10B981?style=flat-square" alt="Native WPF + WASAPI" />
    <a href="https://github.com/chandrath/MicDog/blob/main/LICENSE">
      <img src="https://img.shields.io/badge/License-GPL--3.0-F59E0B?style=flat-square" alt="GPL-3.0 License" />
    </a>
  </p>

  <p>
    <a href="https://github.com/chandrath/MicDog/releases/latest">Download Latest</a> •
    <a href="#what-makes-micdog-different">Features</a> •
    <a href="#get-started">Build from Source</a>
  </p>
</div>

---

## Why I built this

I got tired of juggling separate mute buttons across Zoom, Teams, Discord, and browser tabs, and still having that split-second doubt about whether my mic was actually muted or quietly listening in the background.

Windows shows a tiny mic icon in the taskbar, but it doesn't tell you *which* app just grabbed your microphone, and it doesn't give you a single reliable mute switch.

So I built **MicDog**: a lightweight, native Windows utility that stays completely out of your way until something touches your mic, shows you the **exact app icon** the instant recording starts, and gives you one global mute switch that works everywhere *(with an Elgato Stream Deck plugin included out of the box too)*.

<p align="center">
  <img src="docs/overlay-preview.png" alt="MicDog Floating HUD showing Handy and Discord recording on Sony ECM-S1" width="380" />
  <br/>
  <sub><i>Live floating HUD showing active capture apps (Discord, Chrome, Handy) and the active mic (Sony ECM-S1).</i></sub>
</p>

---

## What makes MicDog different

- **Instant per-app icon detection:** The moment any app opens a capture stream, the floating HUD displays that app's actual icon and name, not just a vague "mic in use" indicator.
- **Dog Mode (Privacy Firewall):** Switch from **Normal Mode** (notify only) to **Dog Mode** to mute the mic by default and prompt **Allow / Deny** on every app request, complete with **Whitelist** (auto-allow in Dog Mode), **Blacklist** (always block in Normal & Dog Mode, by `.exe` name or exact path), and **Global Mute** kill switch.
- **Native & featherweight:** Built directly on **.NET / WPF and Windows WASAPI** (no Electron, no Chromium, no web runtime overhead). Tuned for minimal RAM and near-zero idle CPU.
- **One global hardware-level mute:** Press `Ctrl+Alt+M` (customizable) or click the tray icon once to mute the Windows capture endpoint across every app simultaneously, with optional audio chimes.
- **Dynamic Island-style HUD:** Sleek floating pill with **Detailed** and **Compact** modes, per-state visibility rules (Recording, Muted, Ready, No Device), and quick right-click actions (*Mute*, *Open App Location*, *End Task*).
- **Privacy History & Idle Guard:** Local log of which apps accessed your mic and for how long, plus optional auto-mute when your keyboard and mouse go idle.
- **Elgato Stream Deck ready (bundled):** The Stream Deck plugin is built straight into the installer, so you can see your mic status on a key and mute with one tap without downloading anything from the Elgato Marketplace.

<div align="center">
  <table>
    <tr>
      <td align="center" valign="middle">
        <img src="docs/tray-states.png" alt="MicDog System Tray States: Ready, Recording, Muted, No Mic" width="340" /><br/>
        <sub><i>Mic status in the system tray</i></sub>
      </td>
      <td align="center" valign="middle">
        <img src="docs/streamdeck-preview.png" alt="MicDog Elgato Stream Deck Keys: Ready, Mic On, Muted, No Mic" width="220" /><br/>
        <sub><i>Bundled Elgato Stream Deck plugin</i></sub>
      </td>
    </tr>
  </table>
</div>

---

## Get Started

### Install (Recommended)
1. Download the latest Windows installer (**x64** or **ARM64 Preview**) from [**Releases**](https://github.com/chandrath/MicDog/releases/latest).
2. Run the installer (optionally include the Elgato Stream Deck plugin).
3. Launch **MicDog**: it sits quietly in your system tray. Left-click the tray icon to mute/unmute, or double-click / right-click → **Dashboard** to configure.

### Build from Source
Requires **.NET 10 SDK** on Windows:

```powershell
cd src\MicDog-Win
dotnet build MicDog.csproj -c Release
```

Or run `build.bat` inside `src\MicDog-Win` to generate the x64 and ARM64 preview release builds and Inno Setup installers.

---

## FAQ

**Does it work with Bluetooth, USB, and built-in mics?**
Yes. MicDog mutes at the Windows WASAPI endpoint level, so wired headsets, USB mics, Bluetooth earbuds, and laptop mics all mute together with one hotkey.

**How is this different from the Windows 11 taskbar mic icon?**
Windows only tells you *a* mic is active. MicDog shows the exact app icon (Zoom, Discord, Chrome, OBS, etc.) the second it starts listening, logs every session locally, and gives you a global mute switch.

**What is Dog Mode?**
Dog Mode turns MicDog into a strict microphone firewall: your mic stays muted by default and any unlisted app triggers a quick **Allow / Deny** prompt before it can access your mic. You can **Whitelist** trusted apps to auto-allow them or **Blacklist** apps to always block them (even in Normal Mode), matching either by `.exe` name (surviving app updates) or exact `.exe` path.

**Do I need to download the Elgato Stream Deck plugin from the Marketplace?**
No. It's included right inside the MicDog Windows installer, just tick it during setup.

---

## License

Licensed under the **GPL-3.0** License. Built by **Shree** ([Appsphinx](https://github.com/chandrath/MicDog)).
