# OmenX

**Monitor a game, adjust cooling, and switch power modes without leaving the game window.** OmenX is a lightweight Windows desktop app for supported HP OMEN hardware. Its dashboard, click-through stats, and interactive overlay share one set of sensor readings.

[Get started](#get-started) · [Power modes](#power-modes) · [Fan controls](#fan-controls) · [Shortcuts](#in-game-overlay) · [Troubleshooting](#recovery-and-troubleshooting) · [Development](#development)

| Quick controls · Ctrl + Shift + K | Live stats · Ctrl + Shift + O |
| :---: | :---: |
| ![Interactive overlay with Performance and Custom selected](docs/quick-controls.png) | ![Click-through stats showing usage, temperatures and fan speeds](docs/stats.png) |
| Change a profile or adjust the fan minimum. | Keep the readings visible while playing. |

*Both previews use simulated readings. In this example the fans are running faster than the custom minimum because cooling demand takes priority.*

## Get started

> [!IMPORTANT]
> The current build supports one validated HP hardware configuration. Before building, compare the manufacturer, board and SKU in [the startup check](Firmware.cs) with Windows System Information (`msinfo32`). The dashboard exits on a mismatch. Fan and power controls also check the [BIOS and firmware interface](FanBridge.cs) and [fan table](Cooling.cs). Keep these checks in place when porting the software.

### Requirements

- Windows 11 x64, PowerShell and .NET Framework 4.8 with the 64-bit C# compiler.
- The Intel XTU monitoring components. The build references `XtuCommon.dll` and `XtuInterface.dll` in `%WINDIR%\SysWOW64`. Performance and Eco use the installed monitoring service for CPU temperatures.
- HP's WMI provider for fan access and an NVIDIA driver with NVML for telemetry and NVAPI for power management.

### Build and launch

Run these commands in PowerShell from the folder where you want to keep the project.

```powershell
git clone https://github.com/adhikshit23/OmenX.git
Set-Location OmenX
.\build.ps1
.\OmenX.exe
```

The build produces an unsigned x64 executable in the project folder. It uses locally installed components and downloads no packages. OmenX installs no drivers, services or startup tasks.

1. **Start with monitoring.** Open the dashboard normally to see usage, memory, battery level and power source.
2. **Enable controls.** Click **Enable controls** or select a power mode. Accept the Windows administrator prompt to start a helper while the dashboard stays open. Cancelling leaves monitoring available.
3. **Choose a power mode and fan setting.** Both work on AC and battery. If you want to play without an administrator prompt interrupting the game, enable controls first.
4. **Open the overlay** with **Ctrl + Shift + K**. Choose **Keep stats** to leave just the readings on screen.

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

**More** lets you move the overlay between four corners, pin the dashboard, change refresh speed, hide in the system tray, view system information or hand control back to HP Gaming Hub. Double-click the tray icon to reopen the dashboard. If a shortcut is already in use, use **More** or the tray menu.

**Keyboard lighting** uses the physical **Fn + F4** shortcut to cycle brightness. The dashboard highlights the keys as a visual guide. There is no software brightness slider.

## Monitoring and resource use

- **CPU, GPU and RAM** tiles retain 40 samples each in memory. Additional readings include memory use, VRAM, GPU temperature, peak CPU core temperature, HP platform temperature and both fan speeds when available.
- **Refresh interval** cycles through 1, 2 and 5 seconds on AC. Battery monitoring uses 5 seconds. Active cooling checks every 2 seconds, including in the tray.
- **Background behavior** pauses sampling when both the dashboard and overlay are hidden and no override is active.
- **GPU sampling** uses Windows' busiest GPU engine on battery in Standard with Auto or Max. Other modes can wake the discrete GPU for temperature readings. Eco skips NVIDIA polling when Windows reports the GPU is asleep and releases the monitoring library between samples.
- **Saved preferences** are limited to the custom minimum and overlay corner in `%LOCALAPPDATA%\OmenX`. Power and fan overrides do not automatically reactivate on launch.

## Recovery and troubleshooting

Normal exit and sleep release active overrides. The helper also attempts recovery if the dashboard disconnects or stops sending requests for 15 seconds while it owns an override. Missing required readings or persistent fan under-speed trigger a return to firmware cooling.

| Symptom | What to check |
| --- | --- |
| Build cannot find an XTU assembly | Check both files listed under Requirements. The repository does not redistribute vendor libraries. |
| Controls are unavailable | Check administrator approval, the HP WMI provider, and the firmware checks. A BIOS update can change compatibility. |
| GPU temperature shows a dash | Check the current power mode. Windows GPU counters and a sleeping discrete GPU can provide usage without a temperature reading. |
| Fans run above the slider setting | Check the active power mode, temperatures and CPU load. Custom sets a minimum. |
| Game hides the overlay | Try borderless mode, check the primary display and use **More → Quick controls**. |
| Power or fan settings remain after a forced shutdown | Reopen OmenX, enable controls and select **Standard + Auto**. Verify the active Windows plan, NVIDIA power preference and HP automatic cooling. |

While a temporary plan is active, OmenX stores recovery information in `HKLM\SOFTWARE\OmenX\Restore`. On the next successful helper startup it retries any pending restoration. It preserves a different Windows plan selected externally. Returning fan control to HP uses **Balanced**, which can replace a previous HP performance preset.

## Development

Run the test suite from the repository root in a normal Windows desktop session.

```powershell
.\build.ps1 -Test
```

The suite tests fan curves, battery transitions, thermal overrides, the helper protocol, recovery, overlay interaction and dashboard rendering. It simulates fan and power commands. Live GPU and sensor checks require working hardware and drivers. Preview images are written to `diagnostics\`.

| Area | Source |
| --- | --- |
| Dashboard, charts and overlay | [App.cs](App.cs) · [Dashboard.xaml](Dashboard.xaml) · [Visuals.cs](Visuals.cs) · [Overlay.cs](Overlay.cs) |
| Windows, Intel and NVIDIA readings | [Telemetry.cs](Telemetry.cs) · [BatteryGpu.cs](BatteryGpu.cs) · [CoreSensor.cs](CoreSensor.cs) |
| Power plans and driver preferences | [PowerProfiles.cs](PowerProfiles.cs) · [NvidiaPower.cs](NvidiaPower.cs) |
| Cooling and privileged helper | [Cooling.cs](Cooling.cs) · [FanBridge.cs](FanBridge.cs) · [Firmware.cs](Firmware.cs) · [Controls.cs](Controls.cs) |
| Build and tests | [build.ps1](build.ps1) · [Tests.cs](diagnostics/Tests.cs) · [Fan table fixture](diagnostics/fan-table.hex) |

> [!WARNING]
> The standalone hardware diagnostics in [diagnostics](diagnostics/) are excluded from the app and normal test suite. Several can issue real fan, lighting or power commands. Review each tool before compiling or running it separately.
