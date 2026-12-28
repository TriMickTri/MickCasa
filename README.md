# MickCasa

MickCasa is a Windows desktop photo browser for collections on your PC or an external drive. It indexes JPG, JPEG, and PNG files and stores thumbnails in a local SQLite catalog. You can prepare a portable drive in advance so family members can browse the photos without installing the app or running the first scan themselves.

## Run from source

On Windows, install the .NET 10 SDK. From the repository root, run:

```powershell
dotnet run --project .\src\MickCasa.App\MickCasa.App.csproj
```

Click **Add folders…** and choose a folder with photos. MickCasa scans newly tracked folders automatically. Use **Settings** to manage tracked folders or change thumbnail size, and **Rescan** to pick up later changes. Click a thumbnail to open the viewer, then use **Previous**, **Next**, or the arrow keys to browse the folder.

## Prepare a portable photo drive

Build the portable ZIP from PowerShell:

```powershell
.\installer\Build-Portable.ps1
```

The script writes `artifacts\portable\MickCasa-Family-Drive-win-x64.zip`. The package includes the Windows x64 .NET runtime.

1. Extract the ZIP onto a writable external drive.
2. Copy the photo folders into **Family Photos**. Keep it next to the **MickCasa** folder and **Open MickCasa.cmd**.
3. Double-click **Open MickCasa.cmd** and wait for the initial scan to finish.
4. Close MickCasa before ejecting the drive. Recipients can open the same launcher to browse the prepared catalog.

The catalog and cached thumbnails travel in `MickCasa\Data`. If Windows assigns a different drive letter, MickCasa updates the saved paths on startup and reuses the existing thumbnails.

## Build the Windows installer

Install the [Inno Setup compiler](https://jrsoftware.org/inno-setup/downloads), then pass its `ISCC.exe` path to the build script:

```powershell
.\installer\Build-Installer.ps1 -Compiler 'C:\Path\To\ISCC.exe'
```

The script writes `artifacts\installer\MickCasa-Setup-0.1.0-win-x64.exe`. The installer targets Windows 11 and Windows 10 22H2 on x64-compatible PCs. It includes .NET, installs for the current user, and adds a Start menu shortcut. The generated installer is unsigned, so Windows may display a SmartScreen warning.

## Catalog and privacy

The standard build stores data under `%LOCALAPPDATA%\MickCasa`. Set `MICKCASA_DATA_DIR` before starting that build to use a separate catalog. Use **Protect selected…** to put a folder and its subfolders behind the **Protected folders** password in MickCasa. Windows file permissions still govern the original files, catalog, cached thumbnails, and diagnostic logs.

## Developer notes

| Project | Responsibility |
| --- | --- |
| [MickCasa.App](src/MickCasa.App/) | WPF interface, settings, viewer, and Windows integration |
| [MickCasa.Indexing](src/MickCasa.Indexing/) | Folder scanning, image decoding, and thumbnail generation |
| [MickCasa.Catalog](src/MickCasa.Catalog/) | SQLite catalog, cached thumbnails, and diagnostics |
| [Verification](verification/) | Generated photo fixtures and catalog, indexing, and UI checks |

Run the catalog and scan checks against a new temporary folder:

```powershell
$fixture = Join-Path $env:TEMP ('mickcasa-check-' + [Guid]::NewGuid().ToString('N'))
dotnet run --project .\verification\Verification.csproj -- check $fixture 240
```

The [design document](MickCasa%20Design%20Document%20Updated.docx) describes the scan lifecycle, storage schema, folder protection, and distribution.
