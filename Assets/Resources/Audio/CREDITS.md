# EOSAT-1 VR sounds: credits

All five sounds in this folder were **made for this project** by `tools/make_sounds.py`
(team Artemis3-GP4, GNG1103, 27 Nov 2026), from sine waves and shaped noise with fixed numbers.
No recorded or downloaded audio is used, so there is no third-party licence to follow.

| File | What it is |
|---|---|
| ambience_pad.wav | 64 s seamless low pad (A/E fifths), the background ambience |
| ui_click.wav | soft tick on a button press |
| ui_click_disabled.wav | duller, quieter tick on a greyed-out button |
| alert_bad.wav | gentle two-note falling chime (E5 to C5) when the data goes bad |
| alert_ok.wav | soft rising note (C5 to G5) when the data is good again |

To change a sound, edit the numbers in `tools/make_sounds.py` and run `python tools/make_sounds.py`.
If a downloaded sound is ever added, it must be CC0 / public domain and listed here with its source link.
