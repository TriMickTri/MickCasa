# MickCasa

MickCasa 1.1 is a local-first Windows browser for photos and videos on your PC or a writable external drive. It indexes JPG, JPEG, PNG, MP4, M4V, MOV, AVI, and WMV in tracked folders and stores previews in a local SQLite catalog.

## Browse and organize

- **Folders.** Use **Add folders…** to start scanning. Selecting a folder shows media from that folder and its descendants, grouped by folder. The tree shows only branches with indexed media. Empty tracked roots remain in **Settings**. Use **Rescan** to pick up changes.
- **Gallery.** Drag the sidebar divider to adjust its width. Collapse or expand Library, Folders, Albums, Tags, and Protected folders independently. Use the thumbnail-size slider, **Compact** for a denser gallery without filenames, or **Detailed** for filenames and optional file modification dates.
- **Library.** Browse **All photos and videos**, **Recent** for items modified in the last 30 days, or **Favorites**. Use the viewer star or a tile’s right-click menu to mark or unmark a favorite.
- **Albums and tags.** Create albums in the sidebar or while adding an item. Use **Add to album…** or **Edit tags…** from a tile’s right-click menu or the viewer’s **More** menu. In **Info**, use **+ Add tag** and **×** to save changes directly. Click a tag in Info or in the sidebar to browse matching items.
- **File actions.** Use a tile’s right-click menu to move, copy, send, find, or delete a file. Send opens your compatible default mail client. Right-click a folder to open it in File Explorer.

## View photos and videos

Click a thumbnail to open the viewer and expand the item’s path in the folder tree. Use the edge arrows or the Left and Right keys to navigate, and Esc to return to the gallery. **More** also toggles a thumbnail filmstrip.

Open **Info** for filename, date taken, dimensions, file size, camera, folder, albums, and tags. Drag the Info divider to resize the panel. File sizes use readable units with exact bytes in a tooltip. Missing metadata displays **—**, and **File modified** is shown separately from **Date taken**.

MickCasa applies JPEG EXIF orientation to photos. For MP4, M4V, and MOV playback, it checks for quarter turns in the video track’s display matrix when Windows reports the original aspect ratio. **Rotate** applies a saved 90-degree display adjustment without modifying the file.

Video tiles use Windows-generated preview frames when available and retain a play badge. Use play, pause, restart, or seek in the viewer. Playback and thumbnail extraction depend on Windows media support. Existing videos get preview frames on **Rescan**.

## Run from source

On Windows, install the .NET 10 SDK. From the repository root, run:

```powershell
dotnet run --project .\src\MickCasa.App\MickCasa.App.csproj
```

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

The catalog and cached thumbnails travel in `MickCasa\Data`. If Windows assigns a different drive letter, MickCasa updates the tracked paths and path-based organization metadata on startup and reuses the existing thumbnails.

## Build the Windows installer

Install the [Inno Setup compiler](https://jrsoftware.org/inno-setup/downloads), then pass its `ISCC.exe` path to the build script:

```powershell
.\installer\Build-Installer.ps1 -Compiler 'C:\Path\To\ISCC.exe'
```

The script writes `artifacts\installer\MickCasa-Setup-1.1-win-x64.exe` for version 1.1. The installer targets Windows 11 and Windows 10 22H2 on x64-compatible PCs. It includes .NET, installs for the current user, and adds a Start menu shortcut. The generated installer is unsigned, so Windows may display a SmartScreen warning.

## Catalog and privacy

The standard build stores `catalog.db`, gallery preferences, and diagnostic logs under `%LOCALAPPDATA%\MickCasa`. Set `MICKCASA_DATA_DIR` before starting that build to use a separate catalog. Albums, tags, favorites, and manual rotation refer to file paths. A move through MickCasa carries this metadata to the destination. Renaming or moving a file outside MickCasa leaves its metadata at the old path.

Use **Protect selected…** to put a folder and its subfolders behind the **Protected folders** password in MickCasa. Locked media stays out of the gallery and library views. Windows file permissions govern the original files, catalog, cached previews, and logs.

## Developer notes

| Project | Responsibility |
| --- | --- |
| [MickCasa.App](src/MickCasa.App/) | WPF interface, settings, viewer, and Windows integration |
| [MickCasa.Indexing](src/MickCasa.Indexing/) | Folder scanning, photo decoding, video thumbnail extraction, and orientation metadata |
| [MickCasa.Catalog](src/MickCasa.Catalog/) | SQLite catalog, cached previews, organization metadata, and diagnostics |
| [Verification](verification/) | Generated photo fixtures and catalog, indexing, and UI checks |

Run the catalog and scan checks against a new temporary folder:

```powershell
$fixture = Join-Path $env:TEMP ('mickcasa-check-' + [Guid]::NewGuid().ToString('N'))
dotnet run --project .\verification\Verification.csproj -- check $fixture 240
```

Run the WPF gallery and restart checks with a separate disposable fixture:

```powershell
$fixture = Join-Path $env:TEMP ('mickcasa-window-' + [Guid]::NewGuid().ToString('N'))
dotnet run --project .\verification\Verification.csproj -- fixture $fixture 2400
dotnet run --project .\verification\Verification.csproj -- window $fixture
dotnet run --project .\verification\Verification.csproj -- restore $fixture
```

The [design document](MickCasa%20Design%20Document%20Updated.docx) describes the viewer and gallery, scan lifecycle, storage schema, folder protection, and distribution.
