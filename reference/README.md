# Reference material (local only)

This folder holds the original reference photographs used while designing
PandaPad. Everything in here except this README is excluded from version
control via `.gitignore`.

| File                        | Used for                                                      |
| --------------------------- | ------------------------------------------------------------- |
| `panda-profile-picture.png` | Source for the panda emblem (`tools/assets/build_emblem.py`)  |
| `keyboard-photo.webp`       | Visual reference for the keyboard rendering (`build_keyboard.py`) |

The asset scripts read from this folder only when regenerating assets. The
generated, production-ready assets are committed under `src/PandaPad/Assets/`,
so a normal build never needs these files.
