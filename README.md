# Project Manager (Nugetsupdate)

[Как устроено приложение](ARCHITECTURE.ru.md) | [Deutsch](#deutsch) | [English](#english)

<a id="deutsch"></a>

## Deutsch

Project Manager ist eine TypeScript-Desktopanwendung für Windows, die den typischen Release-Ablauf einer .NET-Solution in einer Oberfläche zusammenführt. Sie prüft und ändert NuGet-Paketversionen, synchronisiert Projektversionen, baut die Solution und veröffentlicht Änderungen sowie Release-Tags in Git.

### Funktionen

- Öffnen von Visual-Studio-Solutions (`.sln`) und automatische Erkennung der enthaltenen C#-Projekte (`.csproj`);
- Anzeige der aktuellen Version jedes Projekts und der gemeinsamen Solution-Version (`Mixed`, wenn sich die Versionen unterscheiden);
- Prüfung der direkten NuGet-Abhängigkeiten mit automatischer Erkennung aller Target Frameworks eines Projekts;
- Ermittlung stabiler Paketversionen aus den konfigurierten NuGet-V2/V3-Quellen;
- Auswahl jeder verfügbaren stabilen Paketversion, einschließlich Zwischenversionen und älterer Versionen für Downgrades;
- separate Zielversion je eindeutigem NuGet-Paket und Übernahme in alle Projekte der Solution, die dieses Paket referenzieren;
- gruppierte Zuweisung einer Paketversion anhand von Präfix, Teilname oder exaktem Paketnamen;
- sofortige Filterung der Paketliste während der Eingabe eines Suchmusters;
- Auswahl einzelner Updates, aller verfügbaren Updates oder Aufhebung der gesamten Auswahl;
- Anwendung der gewählten Paketversionen über `dotnet add package`;
- einheitliche Aktualisierung von `Version`, `FileVersion` und `AssemblyVersion` in allen Projekten der Solution;
- Restore und Release-Build der Solution über die konfigurierte `MSBuild.exe`;
- Ausführung von `git add`, Erstellung eines Commits und Push der aktuellen Branch;
- Erstellung eines Git-Tags anhand eines konfigurierbaren Musters wie `v_{version}` und Push nach `origin`;
- kompaktes Workflow-Protokoll in der Oberfläche und vollständige Diagnoseausgaben in einer separaten Sitzungsdatei;
- grafische Projektstatus `Pending`, `Working`, `Completed` und `Failed` während der Prüfung und Anwendung von Versionen;
- veränderbare Aufteilung zwischen Projektliste und Pakettabelle;
- persistente Speicherung des MSBuild-Pfads und der NuGet-Quellen.

### Voraussetzungen

- Windows 10/11;
- Microsoft Edge WebView2 Runtime;
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (das Repository verwendet SDK `10.0.302` und erlaubt den Roll-forward auf ein neueres Feature Band);
- Visual Studio 2022 oder Visual Studio Build Tools mit MSBuild;
- PowerShell 5.1 (`powershell.exe`);
- Git im `PATH`;
- Zugriff auf die verwendeten NuGet-Quellen und das Git-Repository.

Eine Solution darf gleichzeitig .NET-Framework-Projekte, .NET-Projekte verschiedener Versionen und Multi-Target-Projekte enthalten. Die Anwendung verarbeitet für jede `.csproj`-Datei die von `dotnet` zurückgegebenen Target Frameworks.

Die Projekte müssen `PackageReference` verwenden und mit `dotnet list package` sowie `dotnet add package` kompatibel sein. Das klassische Paketformat `packages.config` wird nicht unterstützt. In der Regel handelt es sich daher um SDK-Style-Projekte; klassische `.csproj`-Dateien können ebenfalls funktionieren, sofern sie `PackageReference` verwenden und mit der `dotnet` CLI kompatibel sind.

### Build und Start

Für den Build werden Node.js und npm benötigt (getestet mit Node.js 24). MSBuild installiert die Pakete und bündelt TypeScript automatisch. Für den Start der veröffentlichten Anwendung ist Node.js nicht erforderlich.

Im Stammverzeichnis des Repositorys ausführen:

```powershell
dotnet restore NugetsManager.sln
dotnet build NugetsManager.sln -c Release
dotnet run --project NugetsManager.App\NugetsManager.App.csproj
```

Der Release-Build wird unter `NugetsManager.App\bin\Release\net10.0-windows` erstellt.

### Verwendung

1. Anwendung starten, **Open solution** wählen und eine `.sln`-Datei öffnen.
2. **Settings** öffnen:
   - vollständigen Pfad zur `MSBuild.exe` eintragen;
   - benötigte NuGet-V2/V3-Feed-URLs hinzufügen und speichern.
3. **Check updates** wählen. Die Projektliste zeigt grafisch, welches Projekt gerade geprüft wird, welche Projekte abgeschlossen sind und wo Fehler aufgetreten sind. Für das ausgewählte Projekt erscheinen die aktuellen und neuesten stabilen Paketversionen.
4. **Package targets...** öffnen. Im oberen Bereich Pakete über `Prefix`, `Contains` oder `Exact name` gruppieren. Die Tabelle wird bereits während der Eingabe des Patterns gefiltert. Eine gemeinsame verfügbare Version auswählen, **Set group target** wählen, die Ziele prüfen und anschließend mit **Apply targets** übernehmen.
5. Bei Bedarf einzelne Ziele direkt in der Haupttabelle ändern, die gewünschten Zeilen markieren oder **Use all** wählen und danach **Apply versions** ausführen. Auch dabei wird der Bearbeitungsstatus pro Projekt angezeigt.
6. Optional eine gemeinsame Projektversion eingeben und **Set version** wählen.
7. Mit **Build** Restore und Release-Build über MSBuild starten.
8. Commit-Nachricht eingeben und **Commit & push** wählen. Die Anwendung fügt alle Änderungen hinzu, erstellt den Commit und führt `git push` aus.
9. Tag-Muster prüfen und **Create tag & push** wählen, um den aufgelösten Tag zu erstellen und nach `origin` zu pushen.

Jeder Arbeitsschritt wird separat gestartet. Dadurch können Workflow-Protokoll und Working Tree vor einem Commit oder der Veröffentlichung eines Tags kontrolliert werden.

### Einstellungen

Die Einstellungen werden im Profil des aktuellen Windows-Benutzers gespeichert:

```text
%APPDATA%\ProjectManager\nuget-sources.json
```

Vollständige Befehlsausgaben, Exitcodes und Fehlermeldungen werden pro Anwendungssitzung im Ordner `Proto` gespeichert. Im Entwicklungsbetrieb liegt der Ordner neben `bin`:

```text
<Projektverzeichnis>\Proto
```

Bei einer veröffentlichten Anwendung ohne `bin`-Verzeichnis liegt `Proto` eine Ebene oberhalb des EXE-Verzeichnisses. Falls dieser Ort nicht beschreibbar ist, wird `%LOCALAPPDATA%\NugetsManager\Proto` verwendet.

Die Oberfläche zeigt nur die wichtigsten, kompakt zusammengefassten Statusmeldungen und hält maximal 2.000 Einträge vor. Die Logliste springt bei neuen Meldungen automatisch zum aktuellsten Eintrag und wird beim Wechsel des ausgewählten Projekts geleert.

Der voreingestellte MSBuild-Pfad lautet:

```text
C:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe
```

Wenn eine andere Visual-Studio-Edition oder nur Build Tools installiert ist, muss dieser Pfad unter **Settings** angepasst werden.

### Funktionsweise der Paketaktualisierung

Die Anwendung führt für jedes Projekt folgende Schritte aus:

1. Abhängigkeiten und alle Target Frameworks mit `dotnet list <project> package --include-transitive --format json` ermitteln;
2. die direkten Abhängigkeiten aus dem Ergebnis verarbeiten;
3. verfügbare Versionen direkt aus den konfigurierten NuGet-V2/V3-Quellen abfragen;
4. Prerelease-Versionen ausschließen, einschließlich Versionen mit einem `-`-Suffix oder `alpha`;
5. die ersten beiden numerischen Komponenten einzeln vergleichen und bei unterschiedlich langen Versionsnummern die restlichen Komponenten als eine Zahl ohne Punkte behandeln. Daher ist `2310.0.4.12` neuer als `221.10105.1` und `231.1.2.37` neuer als `231.1.17`;
6. standardmäßig die neueste stabile Version vorschlagen und die vollständige verfügbare stabile Historie, einschließlich älterer Versionen, in der Liste **Target** anbieten;
7. alle gewählten Ziele mit `dotnet add <project> package <name> --version <version> --no-restore` anwenden, wobei höchstens zwei Projekte gleichzeitig bearbeitet werden;
8. nach dem Schreiben aller ausgewählten Projekte genau einen Restore der gesamten Solution ausführen, damit voneinander abhängige Projekte einen konsistenten Versionsstand sehen;
9. bei einem Fehler alle ausgewählten Projektdateien sowie eine eventuell verwendete `Directory.Packages.props` aus Sicherungen wiederherstellen und anschließend den ursprünglichen Solution-Zustand restoren.

Vor jeder Prüfung liest die Anwendung die Projektversionen erneut aus den Projektdateien. Nach einer erfolgreichen Anwendung der Paketversionen wird die Prüfung automatisch wiederholt, damit **Current**, Paketziele und Projektzähler ohne erneutes Öffnen der Solution den tatsächlichen Zustand anzeigen. Projektstatus und Workflow-Log werden beim Start und Abschluss jedes einzelnen Prüf- beziehungsweise Schreibvorgangs sofort aktualisiert.

Ohne konfigurierte oder erreichbare NuGet-Quellen kann die Anwendung keine verfügbaren Versionen ermitteln. Private Feeds müssen ohne interaktive Anmeldung erreichbar oder bereits in der Umgebung authentifiziert sein.

Wird eine Version unterhalb der installierten Version gewählt, führt die Anwendung ein Downgrade aus. Dies funktioniert sowohl für eine einzelne Projektzeile als auch über **Package targets...** für alle referenzierenden Projekte. Die Kompatibilität wird durch den gemeinsamen Solution-Restore und den anschließenden Build geprüft; eine automatische Kompatibilitätsanalyse vor der Änderung findet nicht statt.

### Git-Operationen

**Commit & push** führt nacheinander aus:

```powershell
git add -A
git commit -m "<Nachricht>"
git push
```

**Create tag & push** führt aus:

```powershell
git tag "<Tag>"
git push origin "<Tag>"
```

Als Repository-Verzeichnis gilt der Ordner der ausgewählten `.sln`-Datei. Vor diesen Aktionen sollten die aktuelle Branch, der konfigurierte Remote und alle Änderungen im Working Tree geprüft werden.

### Projektstruktur

```text
NugetsManager.sln
└── NugetsManager.App
    ├── Models          # Modelle für Projekte, Pakete, Einstellungen und Prozessergebnisse
    ├── Services        # Solution-Analyse, NuGet, Versionen, MSBuild, Git und Einstellungen
    ├── ViewModels      # UI-Zustand und Steuerung des Workflows
    ├── Components      # C# API / IFilePicker
    ├── Client          # TypeScript / Preact
    ├── wwwroot         # HTML / CSS
    └── Program.cs      # WinForms / WebView2 / Kestrel
```

Die Anwendung basiert auf .NET 10, ASP.NET Core, TypeScript, Preact, WebView2 und WinForms.

### Aktuelle Einschränkungen

- unterstützt werden nur C#-Projekte (`.csproj`), die direkt in einer klassischen `.sln` aufgeführt sind;
- unterstützt werden nur `PackageReference`-basierte Projekte, die mit der `dotnet` CLI kompatibel sind; `packages.config` wird nicht unterstützt;
- unterschiedliche Versionen desselben Pakets in mehreren Target Frameworks eines Projekts werden derzeit nach Paketname zusammengefasst;
- aktualisiert werden nur direkte `PackageReference`-Abhängigkeiten, obwohl die Abfrage auch transitive Abhängigkeiten enthält;
- Prerelease-Versionen werden nicht angeboten;
- Git-Operationen erfassen mit `git add -A` alle Änderungen im Working Tree;
- bei Fehlern während Build, Push oder Tag-Erstellung erfolgt kein automatischer Rollback;
- erwartet wird ein reguläres Git-Repository mit konfiguriertem `origin` und gültigen Zugangsdaten.

### Technologien

- C# / .NET 10
- ASP.NET Core / TypeScript / Preact / WebView2 / WinForms
- MVVM
- `dotnet` CLI
- MSBuild
- PowerShell
- Git
<a id="english"></a>

## English

Project Manager is a Windows desktop application built with TypeScript and C# that brings the typical release workflow for a .NET solution into a single interface. It can check and update NuGet packages, synchronize project versions, build the solution, and publish Git changes and release tags.

### Features

- opens Visual Studio solutions (`.sln`) and automatically discovers their C# projects (`.csproj`);
- displays the current version of every project and the common solution version (`Mixed` when versions differ);
- checks top-level NuGet dependencies while automatically detecting each project's target frameworks;
- finds the latest stable package versions in configured NuGet V2/V3 sources;
- allows any available stable package version to be selected, including intermediate and older versions;
- selects a separate target version for every unique NuGet package and applies it across all projects that reference that package;
- assigns a shared target version to package groups matched by prefix, partial name, or exact name;
- supports selecting individual updates, selecting all available updates, and clearing the selection;
- applies selected versions through `dotnet add package`;
- writes the same `Version`, `FileVersion`, and `AssemblyVersion` to every project in the solution;
- restores packages and builds the solution in Release mode using the configured `MSBuild.exe`;
- stages all changes, creates a Git commit, and pushes the current branch;
- creates a Git tag from a configurable pattern such as `v_{version}` and pushes it to `origin`;
- provides a compact workflow log in the UI and writes complete diagnostic output to a separate session file;
- shows color-coded `Pending`, `Working`, `Completed`, and `Failed` badges beside projects while checking or applying versions;
- persists the MSBuild path and NuGet source list between application sessions.

### Requirements

- Windows 10/11;
- Microsoft Edge WebView2 Runtime;
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (the repository pins SDK `10.0.302` and allows rolling forward to a newer feature band);
- Visual Studio 2022 or Visual Studio Build Tools with MSBuild;
- PowerShell 5.1 (`powershell.exe`);
- Git available through `PATH`;
- access to the required NuGet sources and Git repository.

A single solution may contain .NET Framework projects, .NET projects targeting different versions, and projects targeting multiple frameworks. For every `.csproj`, the application uses the frameworks returned by `dotnet`.

Projects must use `PackageReference` and be readable by `dotnet list package` and `dotnet add package`. The legacy `packages.config` package-management format is not supported. This normally means SDK-style projects, although traditional `.csproj` files may also work when they use `PackageReference` and are compatible with the `dotnet` CLI.

### Build and run

Building requires Node.js and npm (tested with Node.js 24). MSBuild restores locked dependencies and bundles TypeScript automatically. The published desktop application runs without Node.js.

Run the following commands from the repository root:

```powershell
dotnet restore NugetsManager.sln
dotnet build NugetsManager.sln -c Release
dotnet run --project NugetsManager.App\NugetsManager.App.csproj
```

The Release build is written to `NugetsManager.App\bin\Release\net10.0-windows`.

### Usage

1. Start the application, select **Open solution**, and choose a `.sln` file.
2. Open **Settings**:
   - enter the full path to `MSBuild.exe`;
   - add the required NuGet V2/V3 feed URLs and save the settings.
3. Select **Check updates**. The table for the selected project displays each package with its current and latest stable version.
4. Open **Package targets...**. In the upper section, match a package group by `Prefix`, `Contains`, or `Exact name`; the main table filters immediately as the pattern is entered. Choose a version common to every match and select **Set group target**, then review the targets and select **Apply targets**.
5. If necessary, adjust individual rows in the main table. Select the required updates or choose **Use all**, then select **Apply versions**.
6. If required, enter a common project version and select **Set version**.
7. Select **Build** to restore packages and build the solution in Release mode through MSBuild.
8. Enter a commit message and select **Commit & push**. The application stages all changes, creates a commit, and runs `git push`.
9. Review the tag pattern and select **Create tag & push** to create the resolved tag and push it to `origin`.

Each stage is started separately, allowing you to review the workflow log and working tree before committing changes or publishing a tag.

### Settings

Settings are stored in the current Windows user profile:

```text
%APPDATA%\ProjectManager\nuget-sources.json
```

Complete command output, exit codes, and error messages are written to one file per application session in the `Proto` folder. During development, the folder is created next to `bin`:

```text
<project directory>\Proto
```

For a published application without a `bin` directory, `Proto` is created one level above the EXE directory. If that location is not writable, `%LOCALAPPDATA%\NugetsManager\Proto` is used.

The UI shows only the most important compact status summaries and retains at most 2,000 entries. The log list automatically follows the latest message and is cleared when the selected project changes.

The default MSBuild path is:

```text
C:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe
```

If a different Visual Studio edition or Build Tools is installed, update this path in **Settings**.

### How package updates work

For every project, the application:

1. retrieves its dependency list and all target frameworks with `dotnet list <project> package --include-transitive --format json`;
2. processes the top-level dependencies returned by that command;
3. requests available versions directly from the configured NuGet V2/V3 sources;
4. excludes prerelease versions, including any version containing a `-` suffix or `alpha`;
5. compares the first two numeric components independently and, for differently sized versions, treats the remaining components as one number without dots (therefore `2310.0.4.12` is newer than `221.10105.1`, while `231.1.2.37` is newer than `231.1.17`);
6. proposes the latest stable version by default and adds the complete available stable history, including older versions, to the **Target** list;
7. applies all selected targets with `dotnet add <project> package <name> --version <version> --no-restore`, processing no more than two projects concurrently;
8. restores the complete solution once after every selected project has been written, so project-reference dependencies observe one consistent package state;
9. if any step fails, restores all selected project files and any shared `Directory.Packages.props` from backup, then restores the original solution state.

Before every check, the application reloads project versions from the project files. After package versions are applied successfully, it automatically repeats the check so **Current**, package targets, and project counts show the actual state without reopening the solution. Project status and the workflow log are updated immediately when each individual check or write operation starts and finishes.

The application cannot determine new versions when no NuGet sources are configured or when the configured sources are unavailable. Private feeds must either be accessible without interactive authentication or already be authenticated in the environment.

Selecting a version below the installed version performs a downgrade. Downgrades are supported for an individual project row and through **Package targets...** for every project referencing the selected package. Compatibility is validated by the shared solution restore and subsequent build; the application does not analyze compatibility before applying the version.

### Git operations

The **Commit & push** action runs:

```powershell
git add -A
git commit -m "<message>"
git push
```

The **Create tag & push** action runs:

```powershell
git tag "<tag>"
git push origin "<tag>"
```

The directory containing the selected `.sln` is treated as the repository directory. Before using these actions, verify the current branch, configured remote, and working-tree changes.

### Project structure

```text
NugetsManager.sln
└── NugetsManager.App
    ├── Models          # projects, packages, settings, and process result models
    ├── Services        # solution analysis, NuGet, versions, MSBuild, Git, and settings
    ├── ViewModels      # UI state and workflow orchestration
    ├── Components      # C# API / IFilePicker
    ├── Client          # TypeScript / Preact
    ├── wwwroot         # HTML / CSS
    └── Program.cs      # WinForms / WebView2 / Kestrel
```

The application is built with .NET 10, ASP.NET Core, TypeScript, Preact, WebView2 and WinForms.

### Current limitations

- only C# `.csproj` files directly listed in a traditional `.sln` file are supported;
- only `PackageReference`-based projects compatible with the `dotnet` CLI are supported; `packages.config` projects are not supported;
- packages using different versions across target frameworks in the same project are currently grouped by package name;
- only top-level `PackageReference` dependencies are updated, even though the listing command includes transitive dependencies;
- prerelease versions are not offered;
- Git operations stage every working-tree change with `git add -A`;
- changes are not rolled back automatically when the build, push, or tag creation fails;
- the application expects a regular Git repository with a configured `origin` and valid credentials.

### Technology stack

- C# / .NET 10
- ASP.NET Core / TypeScript / Preact / WebView2 / WinForms
- MVVM
- `dotnet` CLI
- MSBuild
- PowerShell
- Git
