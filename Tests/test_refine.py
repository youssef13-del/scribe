from pathlib import Path
import unittest
import sys
from types import SimpleNamespace as Item

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "Recognition"))
from refine import words, speaker_turns


class WordTests(unittest.TestCase):
    def test_timing_and_speaker_boundaries(self):
        segment = Item(words=[Item(word=" One", start=0, end=.5),
                              Item(word=" deux", start=.49, end=.75),
                              Item(word=" ثلاثة", start=.9, end=1)])
        rows = list(words([segment], [(0, .5, "A"), (.5, .8, "B")]))
        self.assertEqual([r["Speaker"] for r in rows], ["A", "B", ""])
        self.assertEqual([r["Start"] for r in rows], [0, 500, 900])
        self.assertEqual(rows[-1]["Text"].strip(), "ثلاثة")

    def test_blank_and_zero_length(self):
        segment = Item(words=[Item(word=" "), Item(word="yes", start=0, end=0)])
        self.assertEqual(list(words([segment], [])), [
            dict(Start=0, End=1, Text="yes", Speaker="")])

    def test_annotation_types(self):
        t = Item(start=0.0, end=1.25)
        tracks = Item(itertracks=lambda yield_label: [(t, 3, "B")])
        self.assertEqual(speaker_turns(tracks), [(0.0, 1.25, "B")])
        self.assertEqual(speaker_turns([(t, "B")]), speaker_turns(tracks))

    def test_no_words(self):
        self.assertEqual(list(words([Item(words=None)], [])), [])


if __name__ == "__main__":
    unittest.main()
