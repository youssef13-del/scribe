"""Optional offline worker. Only JSON is written to stdout."""
import json
import os
import sys
from pathlib import Path

os.environ.update(HF_HUB_OFFLINE="1", HF_HUB_DISABLE_TELEMETRY="1",
                  PYANNOTE_METRICS_ENABLED="0", TRANSFORMERS_OFFLINE="1")


def words(segments, turns):
    index = 0
    last = 0
    for segment in segments:
        for w in segment.words or ():
            if not w.word.strip():
                continue
            start = max(last, round(w.start * 1000))
            last = max(start + 1, round(w.end * 1000))
            center = (start + last) / 2000
            while index < len(turns) and turns[index][1] <= center:
                index += 1
            speaker = ""
            if index < len(turns) and turns[index][0] <= center:
                speaker = turns[index][2]
            yield dict(Start=start, End=last, Text=w.word, Speaker=speaker)


def speaker_turns(timeline):
    if hasattr(timeline, "itertracks"):
        return sorted((t.start, t.end, str(label))
                      for t, _, label in timeline.itertracks(yield_label=True))
    return sorted((t.start, t.end, str(label)) for t, label in timeline)


def main(audio, device, diarize):
    root = Path(os.environ["LOCALAPPDATA"]) / "Scribe" / "models"
    model_dir = root / "whisper"
    if not (model_dir / "model.bin").is_file():
        raise FileNotFoundError(model_dir)
    turns = []
    if diarize == "yes":
        from pyannote.audio import Pipeline
        import torch
        import wave
        with wave.open(audio, "rb") as stream:
            samples = torch.frombuffer(bytearray(stream.readframes(stream.getnframes())),
                                       dtype=torch.int16).float().div_(32768).unsqueeze(0)
        pipeline = Pipeline.from_pretrained(str(root / "community-1"))
        pipeline.to(torch.device(device))
        result = pipeline({"waveform": samples, "sample_rate": 16000})
        timeline = result.exclusive_speaker_diarization
        turns = speaker_turns(timeline)
        del pipeline, samples, result
        if device == "cuda":
            torch.cuda.empty_cache()
    from faster_whisper import WhisperModel
    engine = WhisperModel(str(model_dir), device=device, local_files_only=True,
                          compute_type="int8" if device == "cpu" else "float16")
    segments, _ = engine.transcribe(audio, word_timestamps=True, multilingual=True,
                                    condition_on_previous_text=False)
    print(json.dumps(list(words(segments, turns)), ensure_ascii=True))


if __name__ == "__main__":
    main(*sys.argv[1:])
