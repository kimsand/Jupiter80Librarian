# Jupiter-80 Librarian for Windows

A Windows port of the macOS app. It reads Roland Jupiter-80 and Jupiter-50 `.SVD` files and lists their
Registrations, Live Sets and Tones and how they depend on each other.

![Same features as the macOS version](../images/JP80-small.png)

## Using it

Run `Jupiter80Librarian.exe`. It is a single self-contained file and needs no install or .NET runtime.
To open a file, either:

* use **File > Open…** (Ctrl+O),
* drag one or more `.svd` files onto the window, or
* use "Open with" or pass the path on the command line: `Jupiter80Librarian.exe MySounds.SVD`.

Each file opens in its own window, as on the Mac.

| Feature | How |
|---|---|
| Switch list | Tabs, or Ctrl+1 / Ctrl+2 / Ctrl+3 |
| Filter a column | Type in the **Filter** box above it. Every word must match, case-insensitive. Esc clears it. Ctrl+F jumps to the name filter. |
| Jump to an order number | Type it in **Go To** above the Order column and press Enter |
| Sort | Click a column header; click again to reverse |
| Show All / Selected / Used / Unused | Toggle at the bottom of each list |
| Dependencies | Select Live Sets or Tones (Ctrl/Shift-click for several); the right-hand panes list what uses them. Double-click an entry there to jump to it. |
| Recent files | File > Open Recent |

Colours follow the Mac version. INIT sounds are grey. Built-in acoustic tones and PCM waves are purple.
Drum kits and oscillator waveforms are blue.

## Building

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```
cd windows
dotnet build -c Release
dotnet test
dotnet run --project Jupiter80Librarian.Win
```

To make the single-file exe:

```
dotnet publish Jupiter80Librarian.Win -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

The GitHub Actions workflow in `.github/workflows/windows.yml` does the same on every push and uploads the exe
as a build artifact.

## Layout

* `Jupiter80Librarian.Core`: the SVD parser and the list, filter and dependency logic. It is a line-for-line
  port of the Swift model (`SVDFile`, `SVDRegistration`, `SVDLiveSet`, `SVDTone`). `Mapping.cs` is generated
  from `Mapping.swift`. Plain .NET 8, so it also builds and tests on Linux and macOS.
* `Jupiter80Librarian.Win`: the Windows Forms UI.
* `Jupiter80Librarian.Tests`: xUnit tests against `soundfiles/MiamiVice.SVD`.
