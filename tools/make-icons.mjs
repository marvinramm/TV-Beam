// Renders the TV Beam logo (docs/logo.svg) into the README, Windows and Android TV banner images.
// Needs Node and Playwright's Chromium. Run from the repo root:  node tools/make-icons.mjs
import { createRequire } from 'node:module';
import { readFileSync, writeFileSync } from 'node:fs';

const require = createRequire(import.meta.url);
const { chromium } = require('playwright');

const logo = readFileSync('docs/logo.svg', 'utf8').replace(/ width="\d+" height="\d+"/, ' width="100%" height="100%"');
// The glyph alone (no tile), for the TV banner.
const glyph = logo.replace(/<rect [^>]*\/>/, '');

const browser = await chromium.launch();
const page = await browser.newPage();

async function render(html, width, height, transparent = true) {
  await page.setViewportSize({ width, height });
  await page.setContent(`<html><body style="margin:0;width:${width}px;height:${height}px;overflow:hidden">${html}</body></html>`);
  await page.evaluate(() => document.fonts.ready);
  return page.screenshot({ omitBackground: transparent, type: 'png' });
}

// The tile spans 4..104 of the 108 box: crop it so it fills the image.
const tile = size => render(
  `<div style="width:${size * 108 / 100}px;height:${size * 108 / 100}px;margin:${-size * 4 / 100}px">${logo}</div>`, size, size);

writeFileSync('docs/icon.png', await tile(256));
writeFileSync('windows/src/TvBeam.Desktop/Assets/Icon.png', await tile(128));

// .ico with PNG images (Windows Vista and newer).
const sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
const pngs = [];
for (const s of sizes) pngs.push(await tile(s));
const header = Buffer.alloc(6 + 16 * sizes.length);
header.writeUInt16LE(0, 0); header.writeUInt16LE(1, 2); header.writeUInt16LE(sizes.length, 4);
let offset = header.length;
sizes.forEach((s, i) => {
  const e = 6 + 16 * i;
  header.writeUInt8(s % 256, e); header.writeUInt8(s % 256, e + 1);
  header.writeUInt16LE(1, e + 4); header.writeUInt16LE(32, e + 6);
  header.writeUInt32LE(pngs[i].length, e + 8); header.writeUInt32LE(offset, e + 12);
  offset += pngs[i].length;
});
writeFileSync('windows/src/TvBeam.Desktop/Assets/TvBeam.ico', Buffer.concat([header, ...pngs]));

// Android TV launcher banner (320x180 at xhdpi).
writeFileSync('receiver/src/main/res/drawable-xhdpi/banner.png', await render(`
  <div style="width:320px;height:180px;display:flex;align-items:center;justify-content:center;gap:10px;
              background:linear-gradient(135deg,#4F46E5 0%,#7C3AED 55%,#C026D3 100%);
              font:700 40px Inter,'Segoe UI',sans-serif;color:#fff;letter-spacing:-0.5px">
    <div style="width:104px;height:104px;margin:0 -8px 0 -14px">${glyph}</div><span>TV Beam</span>
  </div>`, 320, 180, false));

await browser.close();
