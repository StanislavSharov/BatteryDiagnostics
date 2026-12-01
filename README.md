# BatteryDiagnostics

**A Windows desktop interface and Arduino firmware for controlling an electronic load and recording battery voltage and current over serial.**

![C#](https://img.shields.io/badge/C%23-512BD4?style=flat)
![WPF](https://img.shields.io/badge/UI-WPF-0078D4?style=flat)
![.NET 5](https://img.shields.io/badge/.NET-5.0-512BD4?style=flat)
![Arduino](https://img.shields.io/badge/Firmware-Arduino-00878F?style=flat)
![I2C and serial](https://img.shields.io/badge/Interfaces-I2C%20%2F%20Serial-555555?style=flat)

## Overview

BatteryDiagnostics connects a desktop measurement workflow to a physical electronic-load prototype. The operator sends load commands, observes voltage and current, and exports measurements for later analysis. An Arduino sketch reads a shunt-based sensor over I2C and adjusts a PWM output toward a requested current.

The project is intended for supervised bench experiments and demonstrates integration across embedded control, serial communication, and a WPF user interface. The mode named `CAP` records discharge voltage thresholds; it does **not** calculate capacity in Ah/mAh or energy in Wh.

## Hardware and software gallery

User-supplied photographs and a software screenshot. Select an image to open the original at full size. The images document the prototype, not a verified wiring guide or measurement-accuracy test.

### Software

[![BatteryDiagnostics desktop interface showing a CAP session](assets/images/software-cap-session.png)](assets/images/software-cap-session.png)

*Command templates, live readings, and structured results during a CAP session. Displayed values are from the supplied screenshot, not benchmark results.*

### Physical hardware

| Controller | Electronic load | Current-sensor module |
| --- | --- | --- |
| [![Arduino controller and attached components](assets/images/arduino-controller-detail.png)](assets/images/arduino-controller-detail.png) | [![Electronic-load board and heatsink](assets/images/electronic-load-board.png)](assets/images/electronic-load-board.png) | [![Current-sensor breakout with shunt](assets/images/current-sensor-module.png)](assets/images/current-sensor-module.png) |
| UNO-marked controller with external resistor/capacitor assembly. | Load board with heatsink and screw terminals. | Sensor breakout with an R100-marked shunt; firmware targets INA226 registers. |

[Controller side view](assets/images/arduino-controller-side-view.png) provides another angle of the attached components. Exact component values and wiring require confirmation.

## Implemented features

- **Serial connection management:** COM-port discovery at startup, editable port selection, connect/disconnect, and status/error reporting.
- **Command workflow:** editable commands, reusable templates, clipboard copying, and a STOP button.
- **Live telemetry:** voltage, current, PWM value, and mode; idle firmware emits `LIVE` records approximately every 800 ms, with additional processing time.
- **Load control:** timed current steps, voltage-threshold discharge logging, and manual PWM control.
- **Measurement history:** structured `STEP`, `CAP`, and `CAP_END` records, plus a separate timestamped raw log with transmitted commands.
- **Export:** measurement CSV and raw-log TXT; independent controls clear each history.
- **Connection cleanup:** normal disconnect and window closure attempt to send `STOP` before disposing the serial connection.

### Command protocol

Commands are ASCII text terminated by a newline at **9600 baud**. Parameters below describe the protocol, not validated electrical operating limits.

| Command | Firmware behavior |
| --- | --- |
| `STEP <mA> <seconds>` | Regulates toward the target during an initial settling loop and the requested interval, logs one summary, then sets PWM to zero. |
| `CAP <mA> <Vstart> <Vstep> <Vend>` | Regulates toward the target, begins threshold logging at or below `Vstart`, and stops at or below `Vend`. |
| `PWM <value>` | Sets manual PWM, clamped to 0–255. |
| `STOP` | Sets the stop flag and PWM to zero; acknowledges with `OK;MODE=STOP`. |

Firmware telemetry uses semicolon-separated `KEY=value` fields: `MODE`, `T` (elapsed milliseconds), `ITmA` (target current), `V` (bus voltage), `I` (measured amperes), `PWM`, and optional `TH` (voltage threshold). Target current and measured current are distinct values.

## System architecture

```mermaid
flowchart LR
    UI[WPF desktop UI] <--> VM[MainViewModel]
    VM <--> SERIAL[SerialTelemetryReader]
    SERIAL <-->|USB serial, 9600 baud| MCU[Arduino firmware]
    MCU -->|I2C register reads| SENSOR[INA226 sensor]
    SENSOR -->|Voltage and current feedback| MCU
    MCU -->|D9 PWM control path| LOAD[Electronic load]
    BAT[Battery under test] -->|Discharge power path| LOAD
    BAT -.->|Measured through sensor circuit| SENSOR
    VM --> FILES[CSV and TXT exports]
```

This is a functional architecture, not a schematic. The repository does not establish the sensor's placement in the power path or the external PWM-conditioning circuit.

## Technology stack and hardware components

| Layer | Repository evidence |
| --- | --- |
| Desktop | C#, XAML, WPF; SDK-style project targeting `net5.0-windows`. |
| UI organization | `INotifyPropertyChanged`, `ObservableCollection`, and a custom `ICommand` implementation. |
| Serial transport | `System.IO.Ports` **5.0.1**; background line reader with cancellation and error events. |
| Other declared dependency | `Clipboard.Abstraction` **1.2.1**; current clipboard code calls `System.Windows.Clipboard` directly. |
| Firmware | Arduino C++ sketch using the core `Wire` library, `Serial`, and `analogWrite`. |
| Measurement interface | Firmware targets INA226 shunt/bus registers, scanning I2C addresses `0x40`–`0x4F`. |
| Current conversion | Firmware assumes a **0.10 Ω** shunt; this is a code constant, not a verified calibration. |
| Controller and load | Photos show an UNO-marked board, an external resistor/capacitor assembly, and a heatsink-equipped electronic-load board. No schematic or bill of materials is included. |

## Engineering highlights

- **UI and transport separation:** [SerialTelemetryReader](BatteryDiagnostics/Services/SerialTelemetryReader.cs) owns the port and background read loop; [MainViewModel](BatteryDiagnostics/ViewModels/MainViewModel.cs) parses telemetry and dispatches UI updates onto the WPF thread.
- **Tolerant telemetry parsing:** recognizes named fields, ignores unknown fields, accepts decimal commas or points for floating-point values, and supports a legacy single-field `V=...` format.
- **Bounded in-memory history:** retains up to 800 raw lines and 5,000 structured rows, removing the oldest entries when full.
- **Feedback-based PWM adjustment:** [firmware](firmware/BatteryDiagnosticsFirmware/BatteryDiagnosticsFirmware.ino) averages samples and selects PWM increments of 1, 2, 6, or 12 according to current error, with output clamped to 0–255. This is a simple incremental controller, not a PID controller.
- **Analysis-oriented export:** CSV uses semicolon delimiters and Slovak decimal-comma formatting (`sk-SK`), with elapsed time converted to seconds. Columns are `Time_s`, `Mode`, `Target_mA`, `Voltage_V`, `Current_A`, `PWM`, and `Threshold_V`.

## Repository structure

```text
BatteryDiagnostics.sln
BatteryDiagnostics/
  BatteryDiagnostics.csproj       WPF target and NuGet dependencies
  App.xaml                       Application entry point
  MainWindow.xaml                Controls, telemetry, and results tabs
  MainWindow.xaml.cs             View setup, log scrolling, shutdown
  ViewModels/MainViewModel.cs     Commands, parsing, state, and exports
  Services/SerialTelemetryReader.cs
  Utils/RelayCommand.cs
firmware/
  BatteryDiagnosticsFirmware/
    BatteryDiagnosticsFirmware.ino
assets/images/                   Supplied hardware photos and screenshot
README.md
```

Build outputs, local release packages, and ZIP archives are ignored by Git and are not prerequisites for building from source.

## Getting started

### Prerequisites

- Windows for the WPF application.
- A .NET SDK capable of building `net5.0-windows`, with access to the required targeting packs and NuGet packages. Running this framework-dependent application requires the **.NET 5 Windows Desktop Runtime**; a newer runtime alone does not establish compatibility.
- Alternatively, Visual Studio with .NET desktop development support and the required targeting components; open `BatteryDiagnostics.sln`.
- Arduino IDE and the board package appropriate to the actual controller, plus its USB serial driver if needed. The sketch uses `Wire`; no third-party Arduino sensor library is referenced.
- A confirmed sensor/load assembly and documented operating limits before applying a battery load.

### Hardware setup and firmware

1. Confirm the controller model, sensor identity, load-board schematic, power supplies, and battery/load limits. These are not fully documented in the repository.
2. The sketch expects the sensor on the controller's I2C bus (`Wire`) and outputs PWM on **digital pin 9**. Use a verified schematic for sensor power, grounding, shunt placement, and the control path to the load. The photographs alone do not establish these connections.
3. Open `firmware/BatteryDiagnosticsFirmware/BatteryDiagnosticsFirmware.ino` in Arduino IDE. Select the confirmed board and COM port, then verify and upload the sketch.
4. With the hardware in a verified unloaded state, inspect startup output at **9600 baud**. The sketch reports `OK;INA226=0x...` when an address responds, or an error when none is found. Address detection does not validate the sensor model or wiring.
5. Close the IDE's Serial Monitor before connecting the desktop application to the same port.

Battery chemistry, supported voltage/current ranges, calibration, and thermal/electrical limits remain unspecified. The numerical templates in the UI and screenshot are examples in the source, **not recommended settings for an arbitrary battery**.

### Build and run

From the repository root in PowerShell:

```powershell
dotnet restore .\BatteryDiagnostics.sln
dotnet build .\BatteryDiagnostics.sln --configuration Release --no-restore
dotnet run --project .\BatteryDiagnostics\BatteryDiagnostics.csproj --configuration Release --no-build
```

The project has no `global.json` SDK pin or application settings file. Desktop connection settings are entered in the UI; baud rate is fixed to 9600 in the view model and firmware. Sensor conversion constants and PWM pin selection are defined in the sketch.

### Use the desktop application

1. Enter the controller's COM port and select **Connect**. Startup discovery selects the first available port, which may belong to another device.
2. Confirm incoming telemetry in **Raw log (all lines)**. Send `STOP` to check the command/acknowledgment path before a load experiment.
3. After validating hardware limits, enter an appropriate command or select a template and choose **Use template**, then **Send**.
4. Inspect structured results and export CSV or TXT as needed. Export before older records are removed by the history limits.
5. Select **STOP** to end a run, then disconnect.

## Testing and known limitations

No automated test project, CI workflow, calibration record, or reproducible hardware validation dataset is included. The supplied screenshot demonstrates the interface and a recorded session; it does not establish measurement accuracy or successful target-current regulation.

Documentation verification: NuGet restore succeeded, and the Release build passed on Windows with .NET SDK 11.0.100 (17 warnings, zero errors). Warnings concern the unsupported .NET 5 target and nullable annotations outside an enabled nullable context. Application execution and firmware compilation were not verified: this environment lacks the .NET 5 Windows Desktop Runtime and Arduino CLI.

For a supervised verification session with confirmed hardware, check connection and error reporting, STOP acknowledgment, a validated STEP command, CAP threshold/end records, and both export formats. These are suggested checks, not reported test results.

- **Incomplete analysis:** no capacity/energy integration or plots. `RINT` parsing and display exist in the desktop app, but the included firmware neither calculates nor emits internal resistance.
- **Control and acquisition limits:** measurement averaging and delays affect response time. STEP/CAP routines occupy the main loop, so idle `LIVE` telemetry is not continuously emitted during them. Threshold logging can catch up across successive iterations when voltage is already below several thresholds.
- **Limited fault handling:** sensor discovery accepts the first responding address; register reads do not validate returned byte counts. Missing-sensor reporting does not lock out load commands.
- **No independent shutdown guarantee:** disconnect/close sends STOP on a best-effort basis. No host-disconnect watchdog, temperature monitoring, or general overcurrent protection is implemented. CAP's requested end voltage is a software condition, not a documented hardware safety limit.
- **Command handling:** numerical validation is limited; serial reads may wait for a newline. Additional STEP/CAP commands during a run can enter nested routines. Use STOP and wait for the run to finish before starting another.
- **Storage and platform:** histories are in memory until exported; no database or automatic session persistence. The desktop target is Windows and remains on .NET 5.
- **Hardware reproducibility:** exact wiring, supply requirements, component values, calibration, battery chemistry, and safe operating envelope need owner confirmation.

## Roadmap

Proposed future work; none of the following is claimed as implemented:

- Publish a verified schematic, bill of materials, and hardware setup/calibration procedure.
- Add parser/export tests and a simulated serial device for repeatable desktop testing.
- Replace nested measurement routines with a state machine; strengthen command and sensor-read validation.
- Define and validate fault shutdown behavior, including communication loss and hardware protections.
- Add time-based current integration, capacity/energy summaries, and discharge plots.
- Migrate the desktop application to a maintained .NET target and establish CI builds.
