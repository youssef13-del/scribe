# Scribe 1.1 for Windows

Build on Windows 11 x64 using the .NET 10 SDK and the existing build_desktop_app.bat. NuGet restores NAudio.Wasapi 2.2.1. Release.ps1 runs the packaged checks. The Windows workflow also runs the Python tests. No chatbot or dictation service is included.

## Recording

Select **Meeting** to mix the microphone with the chosen playback endpoint. **Application** and **App + mic** prompt for a window and capture that process tree. Other browser tabs may share it. Protected audio and children outside the selected process tree can be silent. Closing the selected process ends capture. There is no fallback to full system output.

Settings lists both endpoints independently. Following the Windows default can switch devices mid-call. A pinned endpoint retries COM disconnects for up to 15 seconds. Audio can be lost while switching. Meeting saves a mono mix when replay is enabled. Optional separate tracks add about 230 MB per hour. The protected copy exports the mix and current transcript only. Removing replay audio also removes separate tracks. Correlation-based echo reduction is approximate. Use headphones if sound bleeds through. The existing voice filter, phrase vocabulary corrections and local translation still apply. Use **Translate to** with **Captions** for bilingual captions. The WAV header checkpoints about once per second alongside the existing transcript journal.

All background options start off. Call detection checks active Windows microphone sessions twice, four seconds apart, and prompts before recording. Browsers also need a recognizable meeting window title. False positives and missed meetings are possible. Obtain consent before recording. Stop manually. Tray mode hides the minimized studio. Double-click the tray icon to return.

Watch a **local** folder to import new supported files after two stable polls and an exclusive read check. Existing paths are skipped when monitoring starts. Paths are handled once per run. Use unique filenames and move completed files into the folder. Re-import failed or missed files manually. Keep private recordings out of watched folders. Watching pauses during active work.

## Review

Under **Tools**, summarize locally to append timestamped extracts and keyword-based decision and action candidates to Notes. Check the excerpts. Use **Subtitles and waveform** to seek, play a cue, adjust milliseconds, edit text, split or join, and export SRT, VTT or JSON. Apply edits preserves the cue count. Export changed segmentation separately. The waveform needs saved audio.

## Speaker groups and revision history

Settings → Models downloads the optional [3D-Speaker CAMPPlus model](https://github.com/k2-fsa/sherpa-onnx/releases/tag/speaker-recongition-models) from GitHub and checks its SHA-256 digest. Review model licensing before commercial use. Tools → Label speakers compares up to five seconds per phrase locally. Short phrases under 700 ms and existing names are skipped. Mixed voices, noise and short turns can cause errors. These groups do not identify people across meetings.

Undo and redo cover up to 80 edits. Local revision history is limited to 16 MB per session and is ignored if the transcript changed outside the editor. Deleting a phrase does not erase earlier versions. Audio tracks and edit history follow sessions into Trash.

## Optional advanced word and speaker pass

Requires saved audio. Install Python 3.11 x64 and prepare a dedicated environment in PowerShell. Review dependencies and model licenses before distribution. No model weights or Python environment are bundled.

~~~powershell
$root = "$env:LOCALAPPDATA\Scribe"
py -3.11 -m venv "$root\refine"
& "$root\refine\Scripts\python.exe" -m pip install "faster-whisper>=1.2,<2" "pyannote.audio>=4,<5"
~~~

Install compatible FFmpeg libraries for torchcodec. Put a complete local multilingual CTranslate2 Whisper model, including model.bin, tokenizer.json, vocabulary and configs, under **%LOCALAPPDATA%\Scribe\models\whisper**. For diarization place the authorized full [Community-1](https://huggingface.co/pyannote/speaker-diarization-community-1) snapshot under **models\community-1** after accepting the provider's terms. CUDA mode needs compatible NVIDIA libraries and GPU-enabled PyTorch. CPU is the default. Large recordings may need substantial RAM.

Select **Refine to words** for offline multilingual segment detection and word times. Language changes within short phrases may be missed. Select **Diarize** first for speaker labels. **Apply speakers** assigns the longest overlapping label to each unnamed phrase. Check errors and undo as needed. Word rows are a working copy. Export them before closing.

## Storage and release

EFS is optional and applies to new session folders on supported Windows editions and volumes. Back up the EFS certificate and recovery key before relying on it. It does not lock out applications running as the same Windows user. Existing sessions, settings, exports and source media are outside this protection.

Set SCRIBE_REQUIRE_SIGNING=1 and SCRIBE_SIGNING_THUMBPRINT on the release machine with SignTool and the certificate installed. Signing uses an online timestamp. Never commit credentials. With update checks enabled, Scribe checks the latest GitHub release at startup. Version tags like v1.1.0 must match Scribe-1.1.0-Offline-Setup.exe and include a SHA-256 asset digest. Download requires approval and matching valid Authenticode certificates on the running app and installer. Installation is manual. Unsigned builds cannot complete this update flow.

## Windows acceptance checks

- Build, extract and self-test. Test an older saved library, replay and an interrupted import.
- Record both sides with headphones and speakers, then pause, resume, unplug and switch defaults. Verify gaps, clock drift, echo and tail clipping over a long call.
- Play two apps and verify only the chosen tree is audible. Close it and verify capture stops.
- Try call prompts and dismissals, minimize and restore, then copy a large recording into a watched folder.
- Refine a multilingual two-speaker WAV on CPU and CUDA. Review word times, export and undo label edits.
- Test EFS success and refusal, signed updates, digest failures and certificate mismatch before shipping.
