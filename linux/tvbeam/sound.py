"""Makes TV Beam the sound output while casting and puts the old output back afterwards."""

import json
import logging
import subprocess
from pathlib import Path

log = logging.getLogger(__name__)

TV_BEAM_OUTPUT = "tv_beam"
_KEY = "default.configured.audio.sink"


def _metadata(*args):
    return subprocess.run(["pw-metadata", *args], capture_output=True, text=True, timeout=5, check=True).stdout


def parse_output(text):
    """The configured output from pw-metadata, or None if the user never chose one."""
    for line in text.splitlines():
        if f"key:'{_KEY}'" in line and "value:'" in line:
            value = line.split("value:'", 1)[1].rsplit("' type:", 1)[0]
            try:
                return json.loads(value).get("name")
            except (ValueError, AttributeError):
                return None
    return None


class OutputSwitch:
    """The old output is written to a file, so it also comes back after a crash."""

    def __init__(self, state_dir):
        self._file = Path(state_dir) / "previous-output.json"

    def use_tv_beam(self):
        self.restore()
        previous = self._current()
        self._file.parent.mkdir(parents=True, exist_ok=True)
        self._file.write_text(json.dumps(previous if previous != TV_BEAM_OUTPUT else None))
        self._set(TV_BEAM_OUTPUT)

    def restore(self):
        if not self._file.exists():
            return
        try:
            previous = json.loads(self._file.read_text())
        except ValueError:
            previous = None
        try:
            if self._current() == TV_BEAM_OUTPUT:  # otherwise the user chose another one meanwhile
                self._set(previous)
            self._file.unlink()
        except (OSError, subprocess.SubprocessError) as e:
            log.warning("the sound output could not be restored: %s", e)

    def _current(self):
        return parse_output(_metadata("0", _KEY))

    def _set(self, name):
        if name:
            _metadata("0", _KEY, json.dumps({"name": name}), "Spa:String:JSON")
        else:
            _metadata("-d", "0", _KEY)
