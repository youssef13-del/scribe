# Scribe 1.1 for Windows

[Download the offline installer](https://github.com/youssef13-del/scribe/releases/latest) · [Studio guide](docs/Studio.md) · [Build from source](#build-from-source)

Record meetings and turn audio or video files into searchable transcripts. Review a phrase alongside the recording, edit subtitles, and export your work. Speech recognition and translation run on your PC.

**Windows 11 x64** · **14 speech languages** · **Offline after installation**

![Scribe recording studio with the default black theme](brand/studio.png)

## Audio device fix in 1.1.5

If you saw a DeviceEnumerator error, close Scribe completely, including its tray icon, then install the latest download over the existing version. Your saved sessions stay in place. Check **Settings → System** for build 1.1.5.

## New in 1.1

- **Ctrl+K** searches phrases, annotations and speaker names across sessions. Select a result to jump to its timestamp.
- **Tools → Revision history** restores edits after reopening a session. The local history can retain previous text, including removed phrases.
- **Settings → Recording** enables separate microphone and playback tracks for Meeting or App + mic. Select **Save audio for replay** as well. Open the session folder from Tools.
- **Settings → Models** downloads the optional speaker model once. Choose **Tools → Label speakers** on a saved recording, review the estimated groups and name them. No Python setup is required.
- The live waveform shows incoming levels. Silence and clipping warnings appear above the recorder. Open **View → Mini recorder** for floating captions.

## Appearance

Scribe starts with a black background and monochrome controls. Existing color choices are preserved. Choose **View → Customize colors → Black** to switch an existing setup. **View → Arcade display** controls the background, animation frame rate, transcript size and optional sounds.

## Features

- Record a microphone, computer output, an application or both sides of a meeting. Import files in batches or watch a folder.
- A searchable library with folders, favorites, tags, preview, bulk selection, Trash, restore and permanent deletion. Name sessions before recording.
- Timestamped phrase replay, editable transcripts, search, bilingual exports and subtitle formats.
- Automatic speech-language detection or manual selection; optional offline translation to 100 target languages.
- A configurable compact recorder opens when minimizing the studio. It stays visible with live captions, recording controls, audio activity and the selected artwork. Disable automatic mini mode in the View menu.
- 11 ASCII artworks with subject-specific movement, customizable palettes and motion controls. Motion respects system animation preferences.

## Artwork and motion

![The original ASCII artwork gallery](brand/gallery.png)

| Artwork | Motion |
| --- | --- |
| Seraph | Wing folds, breathing, drifting hair and halo |
| Moth | Flapping and folding wings |
| Raven | Wing strokes and body movement |
| Eclipse | Pulsing corona |
| Kitsune | Mask tilt and trailing ornaments |
| Rose | Stem and petal sway |
| Koi | Swimming and turning |
| Jellyfish | Bell contraction and trailing tendrils |
| Hourglass | Falling sand |
| Eye | Closing and reopening eyelids |
| Serpent | Undulating body and tail |

Use **View > ASCII artwork gallery** to select a design. Set colors and intensity, adjust animation speed, or turn motion off entirely.



<details>
<summary>Library and compact recorder</summary>

![Library search, filters and session preview](brand/library.png)

![Compact recorder with artwork and captions](brand/mini.png)

![Local models and integrity checks](brand/models.png)

</details>

## Install Scribe

1. Download the **Offline-Setup.exe** asset from the [latest release](https://github.com/youssef13-del/scribe/releases/latest). The source archives are for developers.
2. Run the installer and choose **Install and open**. Scribe installs for your Windows account in `%LOCALAPPDATA%\Programs\Scribe`.
3. Choose **Computer audio** or **Microphone**. You can disconnect from the internet before the first launch.

The offline installer includes the speech and translation models, inference engines and desktop runtime. No account, GPU or separate model download is required. This build is unsigned. Windows may display a publisher warning.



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

One local model handles live speech and imports. Scribe adjusts for level, noise and speech rate. Drafts wait for agreement between recognition passes, so latency varies with CPU load and the audio itself. Timing is per phrase. Use the optional refinement worker for speaker labels after recording.

Review names, numbers and subtitle timing before sharing. Overlapping voices, singing, music, echo, clipping and extreme speeds can cause missing or incorrect words. A clearer original recording usually helps more than replaying a compressed copy.

## Privacy and recovery

- Obtain permission before recording. Audio and transcripts are processed on your PC.
- Sessions live in `%LOCALAPPDATA%\Scribe\sessions`. Optional replay audio uses about 115 MB per hour. Each session can run for up to 23 hours.
- Scribe leaves imported files intact. Interrupted imports retain the original path. Keep the file in place to resume in a new session while preserving the partial transcript.
- New sessions default to unencrypted storage. Enable Windows EFS in settings for future sessions. Exports remain unencrypted. A password-protected archive encrypts only that archive. Keep the password and a backup in a safe place.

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

The first build downloads pinned dependencies and verifies their SHA-256 hashes. Verified assets in `nano-engine` can be reused. [Release.ps1](Release.ps1) extracts the packaged app into an isolated directory and runs the application checks, including local model inference. A successful build produces `dist\Scribe-1.1.5-Offline-Setup.exe`.

To test file import and paced playback, point `SCRIBE_TEST_WAV` to a short local speech sample before building.

```powershell
$env:SCRIBE_TEST_WAV = (Resolve-Path .\sample.wav).Path
.\build_desktop_app.bat
```

Test output stays under `obj`. Keep recordings, transcripts, model caches and signing keys out of Git. For a signed build, install Windows SDK signing tools and set `SCRIBE_SIGNING_THUMBPRINT` to a current-user certificate thumbprint.

### Source guide

- [MainWindow.xaml](MainWindow.xaml) and [Editor.cs](Studio/Editor.cs) define the WPF studio and editing commands.
- [Audio.cs](Capture/Audio.cs), [Recording.cs](Capture/Recording.cs) and [Imports.cs](Studio/Imports.cs) handle capture and file processing.
- [Engine.cs](Recognition/Engine.cs) and [NanoWorker.cs](Recognition/NanoWorker.cs) run native inference in a separate process.
- [Tests.cs](Tests/Tests.cs) contains the self-test entry point. [Installer](Installer) contains the Windows setup sources.

## Components and licensing

- [Cohere Transcribe 2 Nano](https://huggingface.co/CohereLabs/cohere-transcribe-2.0-nano) and the [gn64 CPU INT8 conversion](https://huggingface.co/gn64/cohere-transcribe-2-nano-onnx-int8) use Apache 2.0.
- [SMaLL-100](https://huggingface.co/alirezamsh/small100) with the [PEWTER INT8 conversion](https://huggingface.co/PEWTER/small100-onnx-int8) powers optional translation. See the installed translator-engine folder for notices.
- [ONNX Runtime](https://github.com/microsoft/onnxruntime) and [.NET](https://github.com/dotnet/runtime) ship with their license and third-party notices.

The bundled components have their own licenses. This repository grants no additional redistribution license for the Scribe application, name or icon.
