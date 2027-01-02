# OmenX 2.0

Control cooling and power from a Windows dashboard, a game overlay or the system tray. Hiding the dashboard keeps your current settings active. The [previous version](https://github.com/adhikshit23/OmenX/tree/pre-v2) is available separately.

[Download OmenX.exe for Windows x64](https://github.com/adhikshit23/OmenX/raw/refs/tags/v2.0.0/dist/OmenX.exe) · [Tray controls](#tray-controls) · [Power modes](#power-modes) · [Fan controls](#fan-controls) · [Shortcuts](#in-game-overlay) · [Build](#development)

![OmenX dashboard with simulated temperature, power, usage and fan readings](docs/overview.png)

*Preview with simulated readings. Live temperature and fan values depend on sensor access.*

## Get started

Verify the downloaded file with PowerShell.

```powershell
Get-FileHash .\OmenX.exe -Algorithm SHA256
```

The SHA-256 for version 2.0.0 is `15260BA52E5C1C09B29C958135F7C98D3D762A49C0FA500FC30131854C5CFDDB`.

1. Exit the original OmenX. Both editions use the same single-instance lock. Launching another copy brings the running edition forward.
2. Open **OmenX.exe**. If you downloaded the full project, find it in the **dist** folder. The unsigned x64 app starts in monitoring mode when run normally. The original hardware checks require the HP OMEN 16-wf1096TX with board 8C78 and SKU A0EH4PA#ACJ. The helper also checks BIOS F.20 and the fan table.
3. **Enable controls** requests administrator approval for the existing HP helper. Cancel to keep monitoring only. Control changes are explicit. The app does not reapply an override on startup.
4. Select a power mode and a fan setting. A custom value is a minimum. Choose **Custom** to use it. Temperatures and load can raise the actual target.
5. Use **Hide to tray** or close the dashboard. Click the icon to reopen. To stop the controller, right-click its icon and choose **Restore settings and exit**.

## Tray controls

| State | What stays active |
| --- | --- |
| Dashboard hidden, no overlay, Standard + Auto | The dashboard process exits. The controller waits for events with no periodic sensor polling. |
| Active fan or power override | The same control loop and settings continue. Safety inputs and fan speeds are checked every two seconds. Display-only chart sampling stops. |
| Pinned stats or Quick controls visible | The display process stays open to show current readings. Close the overlay to free its memory. |
| Dashboard minimized | The window stays available on the taskbar. Use the tray for the lowest memory use. |
| Exit or system sleep | OmenX releases active overrides. Missing required sensors, persistent fan under-speed and the helper watchdog can also trigger recovery. |

Right-click the tray icon for Quick controls and stats, or to enable the helper. Once enabled, use the menu to switch power and cooling, change the custom minimum in steps of 100 RPM, or restore Standard + Auto. Hiding the dashboard never selects a different power or fan mode.

**Settings** offers reduced motion, temperature alerts, always on top, close behavior, overlay size and position, refresh interval, and optional launch at sign-in. Sign-in launch uses the current executable path and the `--tray` argument. Turn it off before moving the file. A fresh tray launch waits for a command and does not apply overrides.

[**Session**](docs/session.png) lists up to 60 visible samples, peak CPU, GPU and RAM use, temperatures and fan readings. Export a CSV to keep a copy. Blank sensor values indicate unavailable data. Session history stays in memory until exit or **Clear history**.

## Power modes

A power mode sets CPU and graphics preferences. A fan setting determines the cooling response. The two can be combined.

| Mode | CPU | Graphics | Cooling |
| --- | --- | --- | --- |
| **Performance** | 100% maximum processor state, aggressive boost, performance preference | Intel maximum performance and NVIDIA **Prefer maximum performance** | Keeps the fan choice with a minimum target of **2,500 / 2,800 RPM**. Higher Custom settings and Max take priority. |
| **Eco** | 75% maximum processor state, boost off, efficiency preference | Favors low-power graphics and NVIDIA **Optimal power** | Starts in Silent at **2,000 / 2,300 RPM** when cool. Leaving Eco recalls the previous fan choice. |
| **Standard** | Restores the previous Windows plan | Restores the previous NVIDIA preference | Keeps the selected fan policy. Choose **Auto** for HP-managed cooling. |

**To return everything to automatic control, select Standard and then Auto.** Selecting Auto alone in Performance or Eco keeps that mode's temperature curve active.

OmenX applies the CPU and integrated graphics settings to a temporary copy of the current Windows plan. It changes the **global** NVIDIA power-management preference, which can affect other 3D applications. It leaves game graphics settings, clock offsets, voltages and GPU wattage limits alone. A processor state limit controls performance, so CPU usage can still reach 100% in Eco.

## Fan controls

The first RPM number is the CPU fan and the second is the GPU fan. The supported firmware pairs them 300 RPM apart. The numbers beside the fan icons are measured speeds. A target is a request, and spin-up takes time.

| Setting | Behavior |
| --- | --- |
| **Auto** | Returns cooling to HP Balanced in Standard. Uses adaptive cooling in Performance and Eco. |
| **Silent** | Uses a low minimum and increases speed as the system heats up. Performance retains its higher minimum. |
| **Custom** | Set the slider or use **− / +** in 100 RPM steps. Changes take effect at the next control sample while Custom is selected. |
| **Max** | Requests full cooling at **6,000 / 6,300 RPM**. Allow about 10–15 seconds for spin-up. |

### How speeds are chosen

OmenX uses the highest demand from the applicable sensors and the selected minimum. It raises targets immediately on a higher reading and lowers them gradually as temperatures fall.

- **Performance and Eco** use peak Intel core temperature, HP platform temperature and the active GPU temperature. The CPU curve begins at 56 °C in Performance and 64 °C in Eco. Performance also considers CPU load unless Silent is selected.
- **Standard with Silent or Custom** uses the HP platform sensor, GPU temperature and aggregate CPU load. Intel core monitoring stays off in Standard.
- **Maximum cooling** is requested at 56 °C on the HP platform sensor or 80 °C on the GPU, and at 90 °C on the CPU when core monitoring is active. Standard's adaptive modes also reach maximum demand at 40% CPU load. These are software thresholds. The HP platform reading is separate from the CPU temperature.

OmenX never requests zero RPM. HP may stop idle fans under firmware control. Avoid running another active fan controller alongside OmenX.

## In-game overlay

Use a windowed or borderless game on the primary display. The overlay is a topmost WPF window and does not inject code into games. Exclusive fullscreen can hide it.

| Shortcut | Action |
| --- | --- |
| **Ctrl + Shift + O** | Toggle click-through stats. Mouse input passes through to the game. |
| **Ctrl + Shift + K** | Open or close Quick controls. Closing restores the prior stats visibility. |
| **Ctrl + Shift + 1 / 2 / 3 / 4** | Select Auto / Silent / Custom / Max while Quick controls is open and fan access is enabled. |

| **Ctrl + Shift + H** | Reopen the dashboard, including from the tray. |
| **Ctrl + Q** | Restore and exit while the dashboard has focus. |
| **Esc** | Dismiss settings or session history. |

Use **Settings** to move the overlay between four corners or choose 85%, 100% or 115% scale. Tray commands remain available when a shortcut is already in use. Use **Fn + F4** on the laptop for keyboard lighting.

| Quick controls | Click-through stats |
| --- | --- |
| ![Simulated controls](docs/quick-controls.png) | ![Simulated stats](docs/stats.png) |

## Monitoring and resource use

- **CPU, GPU and RAM** tiles retain 40 samples each in memory. Additional readings include memory use, VRAM, GPU temperature, peak CPU core temperature, HP platform temperature and both fan speeds when available.
- **Refresh interval** cycles through 1, 2 and 5 seconds on AC. Battery monitoring uses 5 seconds. Active cooling checks every 2 seconds, including in the tray.
- **Background behavior** pauses sampling when both the dashboard and overlay are hidden and no override is active.
- **GPU sampling** uses Windows' busiest GPU engine on battery in Standard with Auto or Max. Other modes can wake the discrete GPU for temperature readings. Eco skips NVIDIA polling when Windows reports the GPU is asleep and releases the monitoring library between samples.
- **Saved preferences** live in `%LOCALAPPDATA%\OmenX Desktop`. On first use, the app reads the original minimum and corner if present. It never overwrites the original preference files.

## Recovery and troubleshooting

Normal exit and sleep release active overrides. The helper also attempts recovery if the tray controller disconnects or stops sending requests for 15 seconds while it owns an override. Missing required readings or persistent fan under-speed trigger a return to firmware cooling.

| Symptom | What to check |
| --- | --- |
| Build cannot find an XTU assembly | Check both files listed under Development. The repository does not redistribute vendor libraries. |
| Controls are unavailable | Check administrator approval, the HP WMI provider, and the firmware checks. A BIOS update can change compatibility. |
| GPU temperature shows a dash | Check the current power mode. Windows GPU counters and a sleeping discrete GPU can provide usage without a temperature reading. |
| Fans run above the slider setting | Check the active power mode, temperatures and CPU load. Custom sets a minimum. |
| Game hides the overlay | Try borderless mode, check the primary display and use **Quick controls**. |
| Power or fan settings remain after a forced shutdown | Reopen OmenX, enable controls and select **Standard + Auto**. Verify the active Windows plan, NVIDIA power preference and HP automatic cooling. |

While a temporary plan is active, OmenX stores recovery information in `HKLM\SOFTWARE\OmenX\Restore`. On the next successful helper startup it retries any pending restoration. It preserves a different Windows plan selected externally. Returning fan control to HP uses **Balanced**, which can replace a previous HP performance preset.

## Development

Use Windows 11 x64, PowerShell, .NET Framework 4.8, the installed Intel XTU monitoring service and its XtuCommon.dll and XtuInterface.dll assemblies in %WINDIR%\SysWOW64. The original HP WMI provider, NVIDIA NVML and NVAPI are required for their respective hardware features. No vendor binaries are included.

From the source directory in a normal, non-elevated Windows desktop session, run the tests and then build the portable app.

```powershell
.\build.ps1 -Test
.\build.ps1
```

The suite checks tray standby, active preset retention through hide and restore, session exports, fan curves, battery transitions, thermal overrides, the helper protocol, recovery, overlay interaction and dashboard rendering. It simulates fan and power commands. Live GPU and sensor checks require working hardware and drivers. Preview images are written to `diagnostics`.

| Area | Source |
| --- | --- |
| Resident controller and display communication | [Resident.cs](Resident.cs) · [Session.cs](Session.cs) |
| Motion, preferences and session history | [Studio.cs](Studio.cs) |
| Dashboard, charts and overlay | [App.cs](App.cs) · [Dashboard.xaml](Dashboard.xaml) · [Visuals.cs](Visuals.cs) · [Overlay.cs](Overlay.cs) |
| Windows, Intel and NVIDIA readings | [Telemetry.cs](Telemetry.cs) · [BatteryGpu.cs](BatteryGpu.cs) · [CoreSensor.cs](CoreSensor.cs) |
| Power plans and driver preferences | [PowerProfiles.cs](PowerProfiles.cs) · [NvidiaPower.cs](NvidiaPower.cs) |
| Cooling and privileged helper | [Cooling.cs](Cooling.cs) · [FanBridge.cs](FanBridge.cs) · [Firmware.cs](Firmware.cs) · [Controls.cs](Controls.cs) |
| Build and tests | [build.ps1](build.ps1) · [Tests.cs](diagnostics/Tests.cs) · [Fan table fixture](diagnostics/fan-table.hex) |

> [!WARNING]
> The standalone hardware diagnostics in [diagnostics](diagnostics/) are excluded from the app and normal test suite. Several can issue real fan, lighting or power commands. Review each tool before compiling or running it separately.
