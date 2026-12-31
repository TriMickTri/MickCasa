# MickCasa

MickCasa is a Windows desktop photo and video browser for collections on your PC or an external drive. It indexes JPG, JPEG, and PNG photos and stores their thumbnails in a local SQLite catalog. You can prepare a portable drive in advance so family members can browse the photos without installing the app or running the first scan themselves.

Use **Rescan** to find MP4, M4V, MOV, AVI, and WMV files in tracked folders and generate thumbnails for existing videos. Videos have a play badge, and MickCasa caches the preview frames Windows can extract. Click a video to play it in the viewer, where you can pause, restart, or use the seek bar to jump to a different position. Playback and preview availability depend on Windows media support.

Select a folder in the left pane to browse its photos and videos and those in its subfolders. Each folder with media has its own heading. Opening an item expands its path in the folder tree and keeps the gallery on the folder you selected.

MickCasa honors JPEG EXIF orientation. For MP4, M4V, and MOV playback, it checks the video track’s display matrix for quarter turns when the player still reports the original aspect ratio. Use **Rotate right** in the viewer when a photo or video needs an adjustment. Each click adds 90 degrees to the displayed orientation and saves the adjustment in the catalog.

Use **New album…** in the left pane to create an album, then select its name to browse it. Choose **Add to album…** from a tile’s right-click menu or from the viewer to add an item. You can also enter a new album name in that dialog. Use **Edit tags…** in either place to open the Add/Remove dialog for photos and videos. Albums and tags live in MickCasa’s catalog and refer to the original file paths. Moves through MickCasa carry the metadata to the destination. Moves outside MickCasa require adding the item at its new path.

The viewer lists the albums and tags for the current photo or video. Click a tag in the viewer or under **Tags** in the left pane to browse matching items grouped by folder. Drag the divider to resize the left pane.

## Run from source

On Windows, install the .NET 10 SDK. From the repository root, run:

```powershell
dotnet run --project .\src\MickCasa.App\MickCasa.App.csproj
```

Click **Add folders…** and choose a folder with photos. MickCasa scans newly tracked folders automatically. Use **Settings** to manage tracked folders or change thumbnail size, and **Rescan** to pick up later changes. Click a thumbnail to open the viewer, then use **Previous**, **Next**, or the arrow keys to browse the folder.

The window title shows the release version and build number. Settings shows the full build identifier, including the UTC timestamp and GUID. The release version is set manually in [MickCasa.App.csproj](src/MickCasa.App/MickCasa.App.csproj). Each app build advances a local sequence stored in `src/MickCasa.App/obj/build-counter.txt`. Deleting that counter resets the local sequence. The timestamp and GUID still distinguish builds across workspaces.

The Git tag `v1.0` preserves the 1.0 source. To check it out in a separate folder while keeping your 1.1 work open, run this from the repository.

```powershell
git worktree add --detach ../MickCasa-1.0 v1.0
```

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

The script writes `artifacts\installer\MickCasa-Setup-1.1-win-x64.exe` for version 1.1. The installer targets Windows 11 and Windows 10 22H2 on x64-compatible PCs. It includes .NET, installs for the current user, and adds a Start menu shortcut. The generated installer is unsigned, so Windows may display a SmartScreen warning.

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
