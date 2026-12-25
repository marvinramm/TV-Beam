"""Settings, stored as JSON in ~/.config/tv-beam/settings.json."""

import json
import logging
from dataclasses import asdict, dataclass
from pathlib import Path

from .quality import QUALITIES

log = logging.getLogger(__name__)

SOUNDS = ("tv", "both", "pc")


@dataclass(frozen=True)
class Tv:
    name: str
    host: str
    port: int


class Settings:
    def __init__(self, path):
        self._path = Path(path)
        self.quality = "balanced"
        self.sound = "tv"
        self.screen = ""  # "" = main or shared screen, "extra", or a connector like "HDMI-1"
        self.last_tv = None
        self.portal_tokens = {}  # answers of the user, see portal.py
        try:
            stored = json.loads(self._path.read_text())
            for key in ("quality", "sound", "screen"):
                if key in stored:
                    self._assign(key, stored[key])
            if stored.get("last_tv"):
                self.last_tv = Tv(**stored["last_tv"])
            self.portal_tokens.update(stored.get("portal_tokens", {}))
        except FileNotFoundError:
            pass
        except (OSError, ValueError, TypeError, AttributeError) as e:
            log.warning("%s: %s", self._path, e)

    def set(self, key, value):
        """Returns whether something changed. Raises ValueError for an unknown value."""
        if getattr(self, key) == value:
            return False
        self._assign(key, value)
        self.save()
        return True

    def save(self):
        stored = {"quality": self.quality, "sound": self.sound, "screen": self.screen}
        if self.last_tv:
            stored["last_tv"] = asdict(self.last_tv)
        if self.portal_tokens:
            stored["portal_tokens"] = self.portal_tokens
        try:
            self._path.parent.mkdir(parents=True, exist_ok=True)
            self._path.write_text(json.dumps(stored, indent=2) + "\n")
        except OSError as e:
            log.warning("%s: %s", self._path, e)

    def _assign(self, key, value):
        allowed = {"quality": tuple(QUALITIES), "sound": SOUNDS}.get(key)
        if not isinstance(value, str) or (allowed and value not in allowed):
            raise ValueError(f"{key} must be one of {', '.join(allowed or ['a text'])}")
        setattr(self, key, value)
