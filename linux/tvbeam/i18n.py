"""Texts in the language of the system, shared with the GNOME extension."""

import json
import os
from pathlib import Path

_HERE = Path(__file__).resolve().parent


def _load():
    for path in (_HERE / "strings.json", _HERE.parent / "extension" / "strings.json"):
        if path.exists():  # the first one when installed, the second one in the source tree
            return json.loads(path.read_text("utf-8"))
    raise FileNotFoundError("strings.json")


def choose_language(available, environment):
    preferred = environment.get("LANGUAGE", "").split(":")
    preferred += [environment.get(name, "") for name in ("LC_ALL", "LC_MESSAGES", "LANG")]
    return next((name[:2] for name in preferred if name[:2] in available), "en")


_TEXTS = _load()
_LANGUAGE = choose_language(_TEXTS["connect"], os.environ)


def text(key, value=""):
    return _TEXTS[key][_LANGUAGE].replace("%s", value)
