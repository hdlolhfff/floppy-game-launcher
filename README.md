# Floppy Game Launcher

Turn floppy disks into physical Hydra game launchers on Windows. A numeric text filename supplies the Hydra game ID, so inserting a disk containing `653530.txt` launches object ID `653530`. Ejecting the disk resets the launch session but does not close the game.

## Features

- Runs as a lightweight C# Windows application without a console window.
- Watches floppy drive `A:\` continuously.
- Responds immediately to Windows volume notifications when the drive supports them.
- Checks the disk at startup and after Windows volume-arrival notifications.
- Performs no periodic disk polling.
- Compares raw boot, FAT, and root-directory metadata to recognize swapped disks despite stale filesystem state.
- Creates and checks a unique marker in the hidden `A:\things` folder when the disk is writable.
- Provides `Ctrl+Shift+R` as a global shortcut to restart and rescan the floppy device.
- Provides `Ctrl+Shift+Q` as a global shortcut to close the focused game after three seconds.
- Launches the Hydra game named by the numeric `.txt` file once per disk insertion.
- Never closes a game in response to disk removal.
- Starts automatically when the current user signs in.
- Logs media detection and launch activity for troubleshooting.

## Requirements

- Windows 10 or Windows 11
- .NET Framework 4.8
- A floppy drive assigned to `A:\`

## Install

Open PowerShell in this folder and run:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
```

The installer requests administrator access, compiles `FloppyGameLauncher.cs` with Windows' built-in .NET Framework compiler, places the executable in `%LOCALAPPDATA%\FloppyGameLauncher`, registers a highest-privilege scheduled task for the current user's logon, and starts it immediately.

## Configure A Disk

Create an empty `.txt` file in the root of the floppy and use the Hydra object ID as its filename:

```text
653530.txt
```

Another game uses its own ID:

```text
322170.txt
```

File contents are ignored. If multiple numeric `.txt` files are present, the launcher uses the first filename. Hydra must be installed at `%LOCALAPPDATA%\Programs\Hydra\Hydra.exe`.

## How It Works

The application uses a hidden native window to receive Windows volume arrival and removal notifications. It checks `A:\` once at startup and after a volume-arrival notification. It performs no periodic disk access.

Each requested media check starts a lightweight copy of the executable in probe mode. The probe asks the drive to verify its removable media directly, falls back to filesystem readiness when needed, and hashes raw boot, FAT, and root-directory metadata. A changed disk identity causes the stale volume to be dismounted and rescanned. If a driver does not respond within 2.5 seconds, the monitor terminates that probe without freezing.

Press `Ctrl+Shift+R` after swapping disks if Windows does not report the change or still shows the previous disk. The global shortcut restarts the Windows floppy-device class, clears the launch session, and scans the drive again. Do not use it while writing to a floppy.

Press `Ctrl+Shift+Q` while the game window is focused to request that window to close after a three-second delay. The application captures the focused window when the shortcut is pressed, verifies it is still the same window after the delay, and sends a standard Windows close request. It does not force-kill the process. Because this is a global shortcut, it can close any focused application, not only games.

For a file named `<id>.txt`, the application launches Hydra with `hydralauncher://run?shop=steam&objectId=<id>` and remembers that the current disk has launched. It does not retain, inspect, or close the launched game process.

On first detection of a writable disk, the application creates the hidden file `A:\things\disk.id` containing a unique identifier. It compares this marker on later checks as an additional way to recognize disk changes. Marker creation is optional; write-protected disks continue to work without it.

## Logs

The application records timestamped activity in:

```text
%LOCALAPPDATA%\FloppyGameLauncher\floppy-autorun.log
```

## Security

Only use trusted floppy disks. A numeric `.txt` filename can request that Hydra launch its corresponding game.

## Uninstall

Run:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\uninstall.ps1
```
