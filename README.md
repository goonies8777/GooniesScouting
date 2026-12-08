# Goonies Scout — FTC Team #8777 Robotics Scouting Application

*FTC Team #8777 · Never Say Die*

A clean, offline-first, season-agnostic cross-platform **FIRST Tech Challenge (FTC)** scouting application built with **.NET 10, C#, and Avalonia UI** targeting Windows, Linux, macOS, Android, and iOS.

## Solution Structure

- **`GooniesScouting.Core`** — Shared library containing 95%+ of the application: Tactical Dark Goonies #8777 theme, AXAML views, `CommunityToolkit.Mvvm` ViewModels, SQLite data layer (`sqlite-net-pcl`), The Orange Alliance API client, Supabase PostgREST sync service, background sync loop, dynamic `IDataTemplate` renderer, QR offline transfer (`QRCoder`), and `LiveChartsCore` analytics.
- **`GooniesScouting.Desktop`** — Entry point for Windows, Linux, and macOS.
- **`GooniesScouting.Android`** — Thin native wrapper (`AvaloniaMainActivity`).
- **`GooniesScouting.iOS`** — Thin native wrapper (`AvaloniaAppDelegate`).
- **`GooniesScouting.Tests`** — Automated xUnit tests covering SQLite persistence, TOA single-item/list parsing, Supabase native `jsonb` upserts/pulls, dynamic config scoring, QR GZip+Base64 round-trips, and analytics rankings.

## Quick Start

### 1. Run on Desktop (Windows / Linux / macOS)
```bash
dotnet run --project GooniesScouting.Desktop
```

### 2. Run Unit Tests
```bash
dotnet test GooniesScouting.Tests
```

### 3. Build for Android / iOS
Install the .NET mobile workloads once on your build machine:
```bash
dotnet workload install android ios
dotnet build GooniesScouting.Android
dotnet build GooniesScouting.iOS # macOS required for iOS builds
```

## Configuration

### Season-Agnostic Game Config (`season_config.json`)
- A bundled default (`2526 DECODE`) ships inside `GooniesScouting.Core/Assets/season_config.json` (mirrored at the repo root `season_config.json`).
- Point **Remote Season Config URL** in Settings to your GitHub raw URL (e.g., `https://raw.githubusercontent.com/<org>/GooniesScouting/main/season_config.json`) to update game rules each season with zero code changes.

### Supabase Cloud Sync
1. Run [`supabase_setup.sql`](supabase_setup.sql) in your Supabase project's SQL Editor.
2. Open **⚙ API & Cloud Settings** in the app and paste your **Supabase Project URL** and **Anon Key**.
3. The app saves every match to local SQLite first (`IsSynced = false`) and automatically pushes unsynced records every 30 seconds via PostgREST (`Prefer: resolution=merge-duplicates`) whenever connectivity is available.

### The Orange Alliance (TOA) Pre-Event Caching
1. Open **⚙ API & Cloud Settings** and enter your `X-TOA-Key` and `X-Application-Origin`.
2. Enter an Event Key (e.g., `2526-FIM-CMP1`) and tap **Load / Cache Event (TOA)** before arriving at the venue to cache teams, qualification matches, and alliance participants into local SQLite.
3. For offline testing without a TOA API key, tap **Load Offline Sample Event**.

### Offline Pit QR Transfer
When venue cellular reception is unavailable, open **03 Analytics -> Generate Sync QR** to compress unsynced records (GZip + Base64, `GS1:...`) into a scannable QR code, and use **Import QR Payload** on the master pit laptop/tablet to ingest records offline.
