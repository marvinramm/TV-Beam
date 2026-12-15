# Third-party software in TV Beam for Windows

## FFmpeg (`ffmpeg.exe`)

TV Beam runs FFmpeg as a separate program to capture the screen and encode the video.
The `ffmpeg.exe` included in the Windows installer and portable exe is an unmodified **LGPL** build from
[BtbN/FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds) (the exact build is named in
`FFMPEG-VERSION.txt`, its license in `FFMPEG-LICENSE.txt`; the *Licenses* link in the app opens
the folder with these files).

FFmpeg itself is licensed under the GNU Lesser General Public License, version 2.1 or later. This
build was configured with `--enable-version3`, so the **LGPL version 3** applies to `ffmpeg.exe`.
The source code of exactly this FFmpeg version is attached to the same
[release](https://github.com/marvinramm/TV-Beam/releases) as `FFmpeg-source-<commit>.tar.gz`; the
commit is named in `FFMPEG-VERSION.txt`. The build scripts and the versions of the libraries built
into it are at https://github.com/BtbN/FFmpeg-Builds.
You can use any other FFmpeg build (version 6.1 or newer; GPU scaling needs 8.0 or newer, older builds fall back to CPU scaling) by setting the environment variable
`FFMPEG_PATH` to its `ffmpeg.exe`.

## Parsec Virtual Display Driver (not included)

For *TV as an extra screen*, TV Beam can download and install the Parsec Virtual Display Driver
(© Parsec Cloud, Inc.) from `https://builds.parsec.app/vdd/` when you ask it to. The driver is
not part of TV Beam and is installed under its own terms; it can be uninstalled in Windows'
*Settings → Apps*. TV Beam controls it with the interface documented by
[nomi-san/parsec-vdd](https://github.com/nomi-san/parsec-vdd) (MIT License, © 2023 Nguyen Duy).

## NAudio

System audio capture uses [NAudio](https://github.com/naudio/NAudio), Copyright 2020 Mark Heath,
licensed under the MIT License.

## Zeroconf

TV discovery via mDNS uses [Zeroconf](https://github.com/novotnyllc/Zeroconf), Copyright (c) 2016
Claire Novotny, licensed under the MIT License.

## .NET

Microsoft .NET and WPF are licensed under the MIT License, Copyright (c) .NET Foundation and Contributors.

---

MIT License (NAudio, Zeroconf, .NET):

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction,
including without limitation the rights to use, copy, modify, merge, publish, distribute,
sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or
substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES
OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
