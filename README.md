# Unity Emotiv Recorder

A Unity 6 project for recording EEG data using the Emotiv headset and SDK, designed for easy integration, extension, real-time charting, and running on multiple platforms.

---

## Project Overview

This project provides a Unity-based solution for real-time EEG signal acquisition, device management, data recording, and data visualization using Emotiv BCI headsets.  
It leverages the official Emotiv Unity SDK, [XCharts plugin](https://github.com/XCharts-Team/XCharts) for plotting, and custom logic for in-scene control.

---

## Project Structure

- **Assets/**  
  Main Unity assets directory:
  - **Animation/**: Animation clips and controllers.
  - **Font/**: Fonts for UI.
  - **MobileDependencyResolver/**: Dependency management for mobile builds.
  - **NuGet/**: NuGet package management for .NET dependencies.
  - **Packages/**: Third-party or custom unity packages.
  - **Plugins/**: Native plugins or DLLs necessary for integration.
  - **Scenes/**: Main Unity scenes for the application.
  - **Scripts/**:  
    - Emotiv connection and data acquisition  
    - Recording logic  
    - UI management and controls  
    - Device status reporting
  - **Settings/**: Project configuration assets.
  - **StandaloneFileBrowser/**: Cross-platform file dialogs for saving data.
  - **TextMesh Pro/**: Advanced UI text rendering.
  - **XCharts/**:  
    Third-party charting plugin for real-time EEG and statistics visualization ([XCharts](https://github.com/XCharts-Team/XCharts)).

- **Packages/**  
  Unity package manifest and dependencies.

- **ProjectSettings/**  
  Unity project/editor and player settings.

- **Records/**  
  Folder for storing/exporting recorded EEG session data.

- **.idea/**  
  Project metadata for JetBrains IDEs (can be ignored).

- **.gitignore**, **.gitattributes**, **.gitmodules**:  
  Standard repository config and submodule management.

---

## Main Features

- **Emotiv EEG Recording**: Start/stop session recording directly from Unity scenes.
- **Real-Time EEG Visualization**:  
  EEG waveforms and related signals are visualized in real time using the [XCharts plugin](https://github.com/XCharts-Team/XCharts).
- **Device Connection Management**: Connect and monitor Emotiv headset status.
- **Data Export**: Save raw EEG data and markers to standard formats.
- **Cross-Platform Support**: Windows, and possibly other platforms depending on SDKs/plugins.
- **Stand-alone File Dialogs**: Reliable file save/load using StandaloneFileBrowser.
- **Customizable Scenes/UI**: Ready to adapt for your own experiments or feedback applications.

---

## Getting Started

### Prerequisites

- **Unity Editor** (tested with Unity 6, best with Unity 2021+)
- **Emotiv SDK** (see Emotiv’s developer site)
- **XCharts Plugin** ([Download here](https://github.com/XCharts-Team/XCharts))
- Platform drivers for your Emotiv headset

### Setup

1. **Clone the repository with submodules**
   ```bash
   git clone --recurse-submodules https://github.com/Frads01/Unity-Emotiv-Recorder.git
   ```
   Or, if already cloned:
   ```bash
   git submodule update --init --recursive
   ```

2. **Open the project in Unity Hub**
    - Use Unity version 6 or newer for best compatibility.

3. **Import XCharts**
    - If you don’t see an `Assets/XCharts` folder, [download the latest XCharts unitypackage](https://github.com/XCharts-Team/XCharts/releases) and import it into Unity via `Assets > Import Package > Custom Package...`.
    - More details: [XCharts documentation](https://xcharts-team.github.io/XCharts/).

4. **Configure Emotiv SDK**
    - Download and integrate necessary SDK assets for your platform (see Emotiv docs).
    - Check `Plugins/` for Emotiv library files and follow platform-specific setup if needed.

5. **Open and Run Scenes**
    - Open a sample scene from `Assets/Scenes/`.
    - Run in Unity Editor; connect your Emotiv device and press the in-app controls to begin recording.
    - EEG charts should appear live in the UI if XCharts is correctly imported.

6. **Record and Export EEG Session Data**
    - Click record/stop in UI; session files will be saved (by default) in the `Records/` folder or a chosen path.

---

## Developing & Extending

- Scripts are modular and designed for easy extension (add new inputs, analytics, feedback, etc.).
- The use of XCharts allows for advanced EEG and statistical charting.
- All key logic (device, UI, recording, visualization) can be customized to your needs.

---

## Notes

- **XCharts and Emotiv SDK are required for full functionality.**
- Some vendor assets may need to be downloaded individually due to licensing.
- Parts of the project may be intended for desktop use; for mobile, review dependencies/plugins.
- If XCharts does not appear in your assets, follow “Setup” above to install it.

---

## License

See LICENSE file if present.  
Third-party plugins (Emotiv SDK, XCharts, etc.) are subject to their own licensing terms.

---

**Project developed with Unity 6, using Emotiv SDK and XCharts for live EEG visualization.**