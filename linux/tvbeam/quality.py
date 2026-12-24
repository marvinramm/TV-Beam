"""Picture quality levels and the choice of the stream resolution (same rules as on Windows)."""

import math

# name: (longest edge, bits per second)
QUALITIES = {
    "smooth": (1280, 4_000_000),
    "balanced": (1920, 8_000_000),
    "maximum": (2560, 16_000_000),
}


def fit(width, height, quality, tv):
    """Stream size for a screen.

    The TV should show the picture 1:1, because a second scaling step on the TV makes text soft. So
    the screen is fitted exactly to the panel, unless the quality level or the decoder is smaller.
    """
    limit = QUALITIES[quality][0] / max(width, height)
    scale = min(1.0, limit)
    max_w = max_h = math.inf
    if tv.display_width > 0 and tv.display_height > 0:
        panel = min(tv.display_width / width, tv.display_height / height)
        if panel <= limit:
            scale = panel
        max_w, max_h = tv.display_width, tv.display_height
    if tv.max_decode_width > 0 and tv.max_decode_height > 0:
        scale = min(scale, tv.max_decode_width / width, tv.max_decode_height / height)
        max_w = min(max_w, tv.max_decode_width)
        max_h = min(max_h, tv.max_decode_height)
    return _even(width * scale, max_w), _even(height * scale, max_h)


def extra_screen(quality, tv):
    """Size of the extra screen: the TV's panel, so that nothing has to be scaled."""
    known = tv.display_width > 0 and tv.display_height > 0
    return fit(*((tv.display_width, tv.display_height) if known else (1920, 1080)), quality, tv)


def _even(value, limit):
    even = math.floor(value / 2 + 0.5) * 2
    if limit < math.inf:
        even = min(even, limit // 2 * 2)
    return max(16, even)
