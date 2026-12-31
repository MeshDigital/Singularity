# Developing Singularity

## Build and test

```powershell
dotnet build Singularity.sln
dotnet run --project Singularity.csproj
dotnet test Tests/Singularity.Tests/Singularity.Tests.csproj
dotnet test Tests/Singularity.HeadlessTests/Singularity.HeadlessTests.csproj
```

The tests (about 1,100) run in a few seconds. They never touch the real library database: `SINGULARITY_DB_PATH`
points each run at a temporary one. Karaoke tests use synthetic audio (generated "music", charts and vocals),
temporary folders and fakes for the AI worker, LRCLIB, ffmpeg, yt-dlp and USDB, so they need neither a GPU nor the
network.

`Singularity.HeadlessTests` opens the real app without a screen: every page, song select by keyboard, the stage and the
results, with made-up songs, a throwaway profile and no network. It runs on Windows and Linux. Set `SNAP_DIR` to a
folder and it saves a photo of every page there, to look at a design change without clicking through the app.

A running Singularity locks `bin\Debug`. To build or test while it runs, use another output folder
(`dotnet test … -o <folder>`). In that case the few architecture tests that look for the source tree from the output
folder fail; they pass in a normal build.

The Python worker has its own tests:

```powershell
cd inference
.venv\Scripts\python -m pytest
```

## Development flags

| Flag | Does |
|---|---|
| `--offline` | No Soulseek connection and no startup network checks (also `SINGULARITY_OFFLINE=1`) |
| `--open-page <key>` | Opens a page at startup: `Karaoke` (Sing), `Sing`, `MicSetup`, `AddSongs`, `Projects` (Downloads), `Settings`, `Library`, `NowPlaying`, `Search`, `Home`, `Users` |
| `--sing "<song folder>"` | Starts singing that song at startup |
| `--sing-start <seconds>` | …that many seconds in |
| `--phones-local` | Starts the phone server on this computer only (127.0.0.1) and logs its address with the key, to test the phone page in a browser here without Windows asking about network access |
| `--players 1` / `--players 2` | One singer, or a second on player 1's microphone, for this run only |
| `--edit "<song folder>"` | Opens the chart editor on a song Singularity made |
| `--demo-singer` | The song's separated original vocals sing instead of the microphones: player 1 whole, player 2 dropping out for 2.5 s of every 7, so the scores differ. Try the stage, scoring and results without singing (no high scores are saved) |
| `--demo-dancers 2` | Two pretend background dancers per singer, without a Kinect: they join and dance the routine, one well, one a little late, one roughly |
| `--stage "x,y"` | Shows the stage on the display at that desktop position, for this run |
| `--stage window` | Shows the stage in an ordinary window that doesn't take the focus (preview the projector on one screen) |
| `--import "<link or list>"` | Opens Add songs and adds the link, as pasting it would |

Quote paths with spaces. In PowerShell, pass the whole argument string to `Start-Process`, or the path is split.

## Environment variables

| Variable | Does |
|---|---|
| `SINGULARITY_SONGS_DIR` | Extra song folders for this run, separated by `;` |
| `SINGULARITY_DB_PATH` | Use another library database |
| `SINGULARITY_INFERENCE_PYTHON` | The Python of the inference worker (when it isn't found next to the app) |
| `SINGULARITY_INFERENCE_DIR` | The worker's folder |
| `SINGULARITY_INFERENCE_BACKEND=fake` | The worker's deterministic stand-in for the models (tests) |
| `SINGULARITY_MODEL_DIR` | Where the worker keeps model weights |
| `SINGULARITY_WHISPER_MODEL` | Whisper model size (`medium` for about 1.5 GB) |
| `SINGULARITY_FFMPEG` | The ffmpeg the worker uses (the app passes its own) |
| `SINGULARITY_WORKER_PRIORITY=below_normal` | Run the worker below normal priority (the app sets this) |

## The look

- `Themes/DesignTokens.axaml` holds every colour, size and font. Views use its brushes, never a colour of their own.
  To change the accent, change `ColorAccent` (text, lines and icons on dark) and `ColorAccentFill` (behind white text).
- `Themes/Icons.axaml` holds the icons, `Themes/Controls.axaml` the shared styles: `Button` primary, accent, quiet and
  icon; `Border.panel`; `ListBox.segments`; and the text classes poster, page-title, lead and hint.
- Player 1 is blue, player 2 red and player 3 green everywhere (`PlayerColours`), and gold is only for golden notes, records and the winner.
- Titles, scores and lyrics use Barlow Condensed (`assets/fonts`, SIL Open Font License), everything else Inter.
- `StageColours` holds the colours behind song select, the stage and the results: the song's, or the gradient the user
  picked. `StageColours.Deep` keeps a band dark enough for white text.
- Covers behind a page are blurred once, when they load (`CoverArt.Backdrop`), not on every frame.

## The website

`site/` is https://meshdigital.github.io/Singularity/: plain HTML, CSS and one script, no build step. A push to master
that changes it publishes it (`.github/workflows/site.yml`). Its films and pictures are drawn by the app itself, with
made-up songs (`Tests/Singularity.HeadlessTests/SiteMediaTests.cs`); after a change to the look, run
`site/update-media.sh` to make them again. `media/phone.jpg` is a copy of `DOCS/images/phone.jpg`. The download buttons
find the newest installer (2.0 or later) by themselves. The list under "It is an early alpha" is written by hand: take
an item off once it has been tried for real.

## ChartBench

`Tools/ChartBench` measures AI charts against human ones. It runs songs from an UltraStar collection through LRCLIB
and the worker and compares each generated chart with the song's own `song.txt`:

```powershell
$env:SINGULARITY_INFERENCE_PYTHON = "<repo>\inference\.venv\Scripts\python.exe"
dotnet run --project Tools/ChartBench -c Release -- "D:\KARAOKE\songs" "<output folder>" --sample 50
```

It reports per song and as medians:

- recall and precision of note starts within 50 and 100 ms;
- coverage;
- pitch class and within-a-semitone accuracy, also after correcting for a reference in another key;
- the raw lyric and pitch confidences that the quality grade is calibrated on.

Stems are cached in the output folder, so a re-run after a pipeline change only redoes the cheap stages. With
`--recheck` it doesn't run the worker at all: it compares the charts it made before, as they are and after the
import's corrections from the singer's pitch (`ChartNoteCheck`, `ChartMelody`), to try changes to those in minutes. With
`--rebuild` it makes the charts again from the worker's saved output (`analysis.json`) with other chart-builder settings
(`--grid <minimum grid BPM>`, several at once), also without the worker. `--cached` runs only songs whose stems are
already in the output folder. The collection is only read; the output folder must be outside it.

`--rebuild` makes the charts again from each song's saved `analysis.json`, also without the worker, for every
combination of `--grid <minimum grid BPM>` and `--shift <ms, negative = earlier>` (both can be repeated). The first
setting is the baseline; pick a setting on the odd songs and confirm it on the even ones:

```powershell
dotnet run --project Tools/ChartBench -c Release -- "D:\KARAOKE\songs" "<output folder>" --rebuild --grid 200 --grid 400 --shift 0 --shift -20
```

The sync methods were checked the same way: `VideoSync` on the collection's videos with sound against their human
`#VIDEOGAP`, and `ChartSync` on the cached vocal stems against the songs' own charts. Results are in
[ARCHITECTURE.md](ARCHITECTURE.md).

## Releasing

1. Set `<Version>` in `Singularity.csproj` (such as `2.0.0-alpha.2`) and write `DOCS/releases/v<version>.md`.
2. The *Release* workflow (`.github/workflows/release.yml`) builds the zip and the installer with
   `Tools/release-alpha.ps1`, installs it over the previous release with a filled library and settings in it, starts it and
   checks that nothing was lost, then starts it as on a new PC. Its *screenshots* artifact shows what came up.
3. Run the workflow by hand on master with *publish* ticked. It waits for the tests on that commit, then makes the tag and a
   pre-release with those files, the notes and their checksums.

To build the installer yourself, run `Tools/release-alpha.ps1` on Windows with Inno Setup 6 installed.

## Conventions

- Song folders the user collected are read only. Anything Singularity makes goes to its own folders, built in staging
  and moved into place in one step.
- Logins (Soulseek, Spotify, USDB) are stored with Windows data protection, never in `config.ini` or logs.
- The game core (`Singularity.Karaoke`, `Singularity.Contracts`) has no UI dependencies and is tested on its own.
- UI state that a frame needs is taken before the render pass. Changing bound properties while Avalonia renders
  throws.
- Commit per step, with a message that says what changed and why.
