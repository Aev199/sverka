/*
 * Optional offline viewer QA with Playwright and Chromium. Export the real example via:
 *   mkdir -p /tmp/scene
 *   SECTION_APP_SCREENSHOTS=/tmp/scene dotnet test tests/SectionCalc.Tests --filter FullyQualifiedName~SceneWithMaterialDiagram
 *   node tools/viewer3d_browser_check.cjs /tmp/scene/piles-3d.html
 * Additional arguments can be HTML exports of the same four piles before typing or before capacities.
 */
const assert = require('node:assert/strict');
const { pathToFileURL } = require('node:url');
const { chromium } = require('playwright');

async function check(page, file) {
  const by = id => page.locator('#' + id);
  const focus = () => page.evaluate(() => document.activeElement.id);
  await page.setViewportSize({ width: 1180, height: 720 });
  await page.goto(pathToFileURL(file).href);
  await page.waitForFunction(() => window.viewerReady);
  const sizes = [[390, 350], [720, 440], [1180, 500]];
  const scenes = new Map();
  const resize = async width => {
    await page.setViewportSize({ width, height: 720 });
    await page.waitForFunction(() => view.clientWidth === renderer.domElement.clientWidth &&
      view.clientHeight === renderer.domElement.clientHeight);
  };
  for (const [width] of sizes) {
    await resize(width);
    // Check before interacting: Playwright would otherwise scroll hidden controls into view.
    for (const id of ['pileSearch', 'pileSelect', 'fit']) {
      assert.ok(await by(id).evaluate(el => {
        const r = el.getBoundingClientRect();
        return r.width > 0 && r.height > 0 && r.left >= 0 && r.top >= 0 &&
          r.right <= innerWidth && r.bottom <= innerHeight &&
          document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2) === el;
      }), `${id} outside the initial viewport at ${width}px`);
    }
    scenes.set(width, await page.locator('#view canvas').boundingBox());
  }
  const dot = await page.evaluate(() => {
    const rect = renderer.domElement.getBoundingClientRect();
    const pile = piles[0], v = pile.mesh.position.clone().project(camera);
    return { name: pile.data.name, type: pile.data.type, x: rect.left + (v.x + 1) * rect.width / 2,
      y: rect.top + (1 - v.y) * rect.height / 2, stations: pile.data.stations.length };
  });
  assert.equal(await by('pileSelect').locator('option').count(), 5);
  assert.ok(await by('scale').isHidden() && await by('legend').isHidden());
  assert.match(await by('scene-note').textContent(), /не запускает расчёт/);
  assert.match(await by('panel').textContent(), /данные модели/);
  await page.mouse.move(dot.x, dot.y);
  assert.ok((await by('tip').innerText()).includes(dot.name));
  await page.mouse.click(dot.x, dot.y);
  assert.ok((await by('dname').innerText()).includes(dot.name));
  assert.equal(await by('pileSelect').inputValue(), '0');

  for (const [width, minWidth] of sizes) {
    await resize(width);
    const canvas = await page.locator('#view canvas').boundingBox(), card = await by('detail').boundingBox();
    assert.deepEqual(canvas, scenes.get(width), 'Selecting a pile must not resize the scene');
    assert.ok(canvas.width >= minWidth && canvas.height >= 300, JSON.stringify(canvas));
    assert.ok(card && card.x + card.width <= width && card.y < 720);
    assert.ok(await page.evaluate(() => [document.documentElement, document.getElementById('panel'), document.getElementById('detail')]
      .every(el => el.scrollWidth <= el.clientWidth + 1)));
  }
  assert.ok(await by('chart').isHidden());
  await by('display').locator('summary').click();
  assert.equal(await page.getByRole('slider', { name: 'Масштаб' }).count(), 1);
  if (dot.type) {
    const filter = page.getByRole('combobox', { name: 'Тип свай' });
    assert.equal(dot.type, 3);
    await filter.selectOption('3');
    assert.ok(await by('detail').isVisible());
    assert.equal(await by('pileSelect').inputValue(), '0');
    await filter.selectOption('1');
    assert.equal(await focus(), 'typeFilter');
    assert.ok(await by('detail').isHidden() && await by('tip').isHidden());
    assert.equal(await by('dname').textContent(), '');
    assert.equal(await by('pileSelect').inputValue(), '');
    assert.deepEqual(await page.evaluate(() => piles.filter(p => p.shown).map(p => p.data.type)), [1]);
    assert.equal(await by('pileSelect').locator('option').count(), 2);
    await page.getByRole('button', { name: 'Т1' }).press('Enter');
    assert.equal(await filter.inputValue(), '');
  } else {
    assert.ok(await by('typeFilter').isHidden());
    await page.keyboard.press('Escape');
  }

  // Keyboard-only route: find, select, tab into the card, change level, switch quantity and close.
  const search = page.getByRole('searchbox', { name: 'Поиск по имени сваи' });
  await search.fill(dot.name.toLowerCase());
  await page.keyboard.press('Tab');
  assert.equal(await focus(), 'pileSelect');
  await page.keyboard.press('ArrowDown');
  assert.ok(await by('detail').isVisible());
  assert.ok((await by('dname').innerText()).includes(dot.name));
  await page.keyboard.press('Tab');
  assert.equal(await focus(), 'level');
  const level = page.getByRole('slider', { name: 'Отметка' });
  assert.equal(Number(await level.inputValue()), dot.stations - 1);
  const top = await by('values').innerText();
  assert.match(top, /кН·м/);
  await page.keyboard.press('ArrowLeft');
  assert.equal(Number(await level.inputValue()), dot.stations - 2);
  assert.match(await level.getAttribute('aria-valuetext'), /-0,50 м/);
  assert.notEqual(await by('values').innerText(), top);
  await page.keyboard.press('End');
  assert.equal(await by('values').innerText(), top);
  await page.keyboard.press('Home');
  assert.equal(await by('elevation').innerText(), '-18,00 м');
  await page.locator('input[name=q][value=n]').check();
  await by('overlay').uncheck();
  await by('solid').check();
  assert.equal(await level.inputValue(), '0');
  assert.match(await by('dinfo').innerText(), /N, кН/);
  await by('plot').locator('summary').press('Enter');
  await page.waitForSelector('#app.has-plot');
  assert.ok(await by('chart').isVisible());
  if (dot.type) assert.ok(await by('zones').locator('table').isVisible());
  assert.equal(await level.inputValue(), '0');
  await by('fit').click();
  assert.ok(await page.evaluate(() => piles.filter(p => p.shown).every(p => [p.data.tip, p.data.head].every(z => {
    const v = at(p.data.x, p.data.y, z).project(camera);
    return Math.abs(v.x) < 1 && Math.abs(v.y) < 1 && Math.abs(v.z) < 1;
  }))));
  await page.keyboard.press('Escape');
  await page.waitForSelector('#app:not(.has-plot)');
  assert.ok(await by('detail').isHidden());
  assert.equal(await focus(), 'pileSelect');
  assert.deepEqual(await page.locator('#view canvas').boundingBox(), scenes.get(1180));
  await page.keyboard.press('ArrowDown');
  await search.fill('нет такой сваи');
  assert.ok(await by('detail').isHidden() && await by('pileSelect').isDisabled());
  assert.equal(await focus(), 'pileSearch');
  await search.fill('');
  assert.equal(await by('pileSelect').locator('option').count(), 5);
  console.log('Viewer OK:', file);
}

(async () => {
  const files = process.argv.slice(2);
  assert.ok(files.length, 'Pass the exported piles-3d.html');
  const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_EXECUTABLE_PATH,
    args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  try {
    const page = await browser.newPage({ offline: true });
    const errors = [];
    page.on('pageerror', e => errors.push(e.message));
    for (const file of files) await check(page, file);
    assert.deepEqual(errors, []);
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
