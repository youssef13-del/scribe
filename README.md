<img src="brand/Scribe.svg" width="64" height="64" alt="Scribe">

# Scribe for Windows

Turn a meeting, a lecture or a video into a searchable, timestamped transcript. Scribe can listen to your microphone or computer audio as you work, or transcribe a queue of local files. Review the text alongside the audio and export a document or subtitles.

**Windows 11 x64** · **14 languages** · **Offline after installation** · **CPU only**

[Install Scribe](#install-scribe) · [First transcript](#first-transcript) · [Shortcuts](#shortcuts) · [Troubleshooting](#troubleshooting) · [Build from source](#build-from-source)

![Scribe studio with the animated ASCII angel and recording controls](brand/studio.png)

## New in 1.1

- **Phrase replay** — Select a transcript line to jump to its start and see its range on the waveform. Choose **Play phrase** to hear just that section, or click the timestamp to keep playing. Enable **Save audio for replay** before recording or importing.
- **Library browser** — Open **Manage library** to search speech, annotations and notes. Filter by folder, favorites, saved audio or incomplete sessions. Sort by date, title or duration. Preview a transcript, organize it into a folder, assign tags or protect a copy.
- **ASCII angel** — The studio draws its wings, halo and orbit lines from text. The wings move gently when Windows animations are enabled. Turn the artwork off under **View → ASCII angel**.

<details>
<summary>See the library browser</summary>

![Library search, filters and session preview](brand/library.png)

</details>

## Install Scribe

1. Open [Releases](https://github.com/youssef13-del/scribe/releases) and look for `Scribe-1.1-Offline-Setup.exe` under **Assets**. The source archives require a developer build.
2. Run the installer and choose **Install and open**. Scribe installs for your Windows account in `%LOCALAPPDATA%\Programs\Scribe`.
3. Choose **Computer audio** or **Microphone**. You can disconnect from the internet before the first launch.

The offline installer includes the speech model, inference engine and desktop runtime. No account, GPU or separate model download is required. This build is unsigned. Windows may display a publisher warning.

<details>
<summary>Verify the 1.1 installer in PowerShell</summary>

Run this command in the folder containing the downloaded file.

```powershell
(Get-FileHash .\Scribe-1.1-Offline-Setup.exe -Algorithm SHA256).Hash
```

Expected SHA-256 for the published installer

```text
D0C99A81565E5E0F0CFA6DE2F826187F100007FFDC2A6FAF07FEA2F6A19BB8D9
```

If the values differ, do not run the file. A local rebuild can have a different hash.

</details>

## First transcript

**Live audio** — Choose **Computer audio** for sound playing through the default Windows output or **Microphone** for the default input. Enable **Save audio** before starting if you want replay. Press **Ctrl+R** to start and again to stop. Drafts can change as Scribe hears more of the sentence. Open **Captions** for a floating, resizable view.

**Audio or video files** — Press **Ctrl+O** or drop files into the studio. Scribe processes the first audio track of each file in a separate session. For a video you watch at 2× speed, import the original file so Scribe can process the speech at its recorded pace.

**Review and export** — Click a timestamp to replay saved audio. Double-click a line to correct it. Use **Ctrl+F** to find a phrase and **Ctrl+L** to highlight a selected line. **Copy** respects active filters. **Ctrl+S** exports the entire transcript, including hidden lines.

| What you need | Export formats |
| --- | --- |
| Notes or a document | Plain text, Markdown, Word, PDF |
| Timed subtitles | SRT, WebVTT |
| Structured data | JSON |

## Shortcuts

| Action | Shortcut |
| --- | --- |
| Start or stop recording | Ctrl+R |
| Pause or resume | Ctrl+P |
| Import audio or video | Ctrl+O |
| Start a new session or rename one | Ctrl+N or F2 |
| Show or hide the library | Ctrl+B |
| Find, replace or clear filters | Ctrl+F, Ctrl+H or Esc |
| Highlight the selected line | Ctrl+L |
| Undo or redo an edit | Ctrl+Z or Ctrl+Y |
| Export the full transcript | Ctrl+S |

## Languages and accuracy

Scribe automatically detects Arabic, Dutch, English, French, German, Greek, Italian, Japanese, Korean, Mandarin, Polish, Portuguese, Spanish and Vietnamese.

One local model handles live speech and imports. Scribe adjusts for level, noise and speech rate. Drafts wait for agreement between recognition passes, so latency varies with CPU load and the audio itself. Timing is per phrase. Scribe does not translate or automatically identify speakers.

Review names, numbers and subtitle timing before sharing. Overlapping voices, singing, music, echo, clipping and extreme speeds can cause missing or incorrect words. A clearer original recording usually helps more than replaying a compressed copy.

## Privacy and recovery

- Obtain permission before recording. Audio and transcripts are processed on your PC.
- Sessions live in `%LOCALAPPDATA%\Scribe\sessions`. Optional replay audio uses about 115 MB per hour. Each session can run for up to 23 hours.
- Scribe leaves imported files intact. Interrupted imports retain the original path. Keep the file in place to resume in a new session while preserving the partial transcript.
- Local sessions and exports are unencrypted. A password-protected archive encrypts only that archive. Keep the password and a backup in a safe place.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| No live text | Check the default Windows input or output, microphone permissions and the source selected in Scribe. |
| Captions lag behind | Close CPU-intensive apps. For an existing recording, import the original file directly. |
| A video will not import | Check that the first audio track contains speech and Windows Media Foundation supports the codec. Windows N editions may need the Media Feature Pack. |
| A timestamp will not play | Replay requires **Save audio** to be enabled before recording or importing. |
| Lines seem to be missing | Press **Esc** to clear filters. Compare the transcript with the original audio. |

For a reproducible problem, [open an issue](https://github.com/youssef13-del/scribe/issues/new) with the app version, Windows version, audio source, steps and expected result. Issues are public. Remove personal paths and private transcripts, and leave out sensitive recordings.

## Build from source

Use Windows x64 with the .NET 10 x64 SDK, Windows PowerShell and .NET Framework 4.8. From the repository root, run the following in PowerShell.

```powershell
.\build_desktop_app.bat
```

The first build downloads pinned dependencies and verifies their SHA-256 hashes. Verified assets in `nano-engine` can be reused. [Release.ps1](Release.ps1) extracts the packaged app into an isolated directory and runs the application checks, including local model inference. A successful build produces `dist\Scribe-1.1-Offline-Setup.exe`.

To test file import and paced playback, point `SCRIBE_TEST_WAV` to a short local speech sample before building.

```powershell
$env:SCRIBE_TEST_WAV = (Resolve-Path .\sample.wav).Path
.\build_desktop_app.bat
```

Test output stays under `obj`. Keep recordings, transcripts, model caches and signing keys out of Git. For a signed build, install Windows SDK signing tools and set `SCRIBE_SIGNING_THUMBPRINT` to a current-user certificate thumbprint.

### Source guide

- [MainWindow.xaml](MainWindow.xaml) and [Editor.cs](Editor.cs) define the WPF studio and editing commands.
- [Audio.cs](Audio.cs), [Recording.cs](Recording.cs) and [Imports.cs](Imports.cs) handle capture and file processing.
- [Engine.cs](Engine.cs) and [NanoWorker.cs](NanoWorker.cs) run native inference in a separate process.
- [Tests.cs](Tests.cs) contains the self-test entry point. [Installer](Installer) contains the Windows setup sources.

## Components and licensing

- [Cohere Transcribe 2 Nano](https://huggingface.co/CohereLabs/cohere-transcribe-2.0-nano) and the [gn64 CPU INT8 conversion](https://huggingface.co/gn64/cohere-transcribe-2-nano-onnx-int8) use Apache 2.0.
- [ONNX Runtime](https://github.com/microsoft/onnxruntime) and [.NET](https://github.com/dotnet/runtime) ship with their license and third-party notices.

The bundled components have their own licenses. This repository grants no additional redistribution license for the Scribe application, name or icon.
