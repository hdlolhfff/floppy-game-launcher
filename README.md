<img src="docs/floppy.png" width="84" height="84" align="right" alt="Purple floppy disk">

# Floppy Game Launcher

Launch a game in Hydra Neo by inserting a floppy disk. An empty file named `653530.txt` on drive `A:\` tells the launcher to open the game with Steam ID `653530`. The game stays installed on your PC.

**[Download Floppy Game Launcher for Windows](https://github.com/hdlolhfff/floppy-game-launcher/releases/latest/download/FloppyGameLauncher.exe)** · [Release notes](https://github.com/hdlolhfff/floppy-game-launcher/releases)

## Get started

You need Windows 10 or 11, .NET Framework 4.8, a floppy drive assigned to `A:\`, and Hydra with its `hydralauncher://` link handler registered. Make sure the game launches from your Hydra library first.

1. Save `FloppyGameLauncher.exe` in a folder you intend to keep. The executable is standalone.
2. Create a blank text file at the root of a floppy and name it after the game's numeric Steam ID. Enable file extensions in Explorer to avoid a double `.txt` extension.
3. Run the launcher. It starts minimized and checks the drive once. Open the purple floppy icon on the taskbar or in the notification area to see the selected game.
4. Insert a disk to launch its game. If Windows misses the disk change, press **Ctrl+Shift+R**. Ejecting the disk leaves the game running.

### Upgrading an existing installation

Stop the old **Floppy Game Launcher** task in Task Scheduler before replacing its executable. Keep a backup and put the new file at the task's existing path, usually `%LOCALAPPDATA%\FloppyGameLauncher\FloppyGameLauncher.exe`. Start the task again. Its sign-in trigger still works. Version 2 uses Windows' registered Hydra handler, so it can find Hydra Neo after the original Hydra folder has moved.

## Controls

| Control | What it does |
| --- | --- |
| **Launch game** | Reads the disk again and launches the displayed game. If the selection changed, review it and click again. |
| **Rescan** | Updates the display without launching a game. |
| **Ctrl+Shift+R** | Refreshes the drive and launches the game, even if that disk has already launched once. |
| **Ctrl+Shift+Q** | Sends a close request after three seconds to the window that had focus when you pressed the keys. This works on other apps too. |
| **Activity log** | Shows the latest 40 entries. Choose **Refresh** to load newer entries. |
| **Minimize** | Keeps the launcher on the taskbar. |
| **Close (X)** | Hides the window in the notification area. Right-click the tray icon and choose **Exit launcher** to quit. |

Both global shortcuts log silently. A target application can still show its own save or exit prompts. The launcher never force-quits the focused application.

## Startup and drive behavior

- For automatic startup, place a shortcut to the executable in your Windows Startup folder (`shell:startup`). Skip this step if an existing scheduled task already starts the launcher.
- To open the window without launching an inserted game, add `--show` to a shortcut's target. Opening a second copy restores the running window.
- A normal session rescans the drive on **Ctrl+Shift+R**. An already elevated session first restarts the Windows floppy device class to clear stale USB drive listings. **Avoid this shortcut while writing to any floppy disk.**
- The launcher listens for Windows volume changes without polling the drive. A separate scan process keeps the window responsive if the drive stalls.
- The launcher reads filenames and an optional hidden `A:\things\disk.id` marker. It makes no changes to the disk. If there is no numeric text filename in the root, it also checks `A:\things`. When multiple files match in one directory, it selects the first in alphabetical order and logs the choice.
- Only use disks you trust. A valid numeric filename can start the matching game in your library.

## Troubleshooting

If you see a Steam ID instead of a title, the name may be missing from Hydra's local download logs. The ID still works. If the app reports **Hydra unavailable**, check that Hydra is installed and has registered its game links with Windows.

The full log is at `%LOCALAPPDATA%\FloppyGameLauncher\floppy-autorun.log`. A “Sent” entry confirms the handoff to Windows. Check Hydra if the game does not open.

## Uninstall

Choose **Exit launcher** from the tray. Remove the launcher's Startup shortcut or sign-in task if you use one, then remove the executable. The activity log stays in your local app data folder.

## Build and test

The application is written in C# with WPF. The .NET Framework build uses the compiler and Windows libraries already on the machine. From the repository root on 64-bit Windows, run the following command.

```text
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe Launcher\FloppyGameLauncher.csproj /t:Test
```

The output is `Launcher\bin\FloppyGameLauncher.exe`. The tests use temporary folders to simulate disk changes and validate game links. They run without a physical floppy drive or a running Hydra instance.
