// Exercise the published CLI and the offline browser together. Run after a Release build.
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

const ux = process.env.UXASSAY_ROOT ?? '/home/arun/Developer/CanonFlow-Assay/UXAssay';
const { chromium } = await import(pathToFileURL(join(ux, 'node_modules/playwright-core/index.mjs')).href);
const dir = mkdtempSync(join(tmpdir(), 'loupe-gallery-'));
const cli = resolve('src/Loupe.Cli/bin/Release/net11.0/loupe.dll');
const generate = () => execFileSync('dotnet', [cli, 'gallery', dir, '--ui-dir', resolve('ui')]);
const title = 'Finance <img src=x> & "Audit"';
function atlas(folder, names) {
  const root = join(dir, folder);
  mkdirSync(root);
  const artifacts = names.map((html) => ({ html, succeeded: html !== 'overview.html' }));
  for (const html of [...names, 'state-9-stale.html']) {
    writeFileSync(join(root, html), '<!doctype html><title>Test</title><p>' + html + '</p>');
  }
  writeFileSync(join(root, 'loupe-atlas.json'), JSON.stringify({
    schema: 'loupe-atlas-receipt/1.0.0', title,
    counts: { projects: 1, endpoints: 2, domainUnions: 0, dataResources: 1, crossStoreLinks: 1 },
    projects: [{ name: 'Claims.Domain', role: 'Functional Core', language: 'F#', boundaryOrigin: '.fsassayrc' }],
    dataResources: [{ id: 'events', name: 'events', store: 'Apache Kafka', grade: 'inferred', source: 'Claims.fs:8' }],
    crossStoreLinks: [{ from: 'events', to: 'index', mechanism: 'projection', grade: 'inferred' }],
    artifacts
  }));
}

let browser;
try {
  atlas('a-empty', []);
  atlas('b #1', ['overview.html', 'flow-end-to-end.html', 'sequence-1-save#draft.html']);
  generate();
  const index = join(dir, 'index.html');
  const html = readFileSync(index, 'utf8');
  assert.ok(html.includes('src="./b%20%231/flow-end-to-end.html"'), 'Select the first delivered view, even without an explainer or overview');
  assert.doesNotMatch(html, /state-9-stale|overview\.html|<img src=x>/);
  browser = await chromium.launch();
  const page = await browser.newPage({ offline: true, viewport: { width: 1440, height: 920 } });
  const errors = [];
  page.on('pageerror', (error) => errors.push(error.message));
  page.on('request', (request) => { if (/^https?:/.test(request.url())) errors.push(request.url()); });
  page.setDefaultTimeout(4000);
  await page.goto(pathToFileURL(index).href);
  assert.equal(await page.locator('.zoom-links a').count(), 2);
  assert.equal(await page.frameLocator('iframe.diagram-frame').locator('p').innerText(), 'flow-end-to-end.html');
  assert.ok((await page.innerText('#active-view-label')).includes(title));
  for (const text of ['kafka', 'claims.domain', 'inferred']) {
    await page.fill('#system-filter', text);
    assert.equal(await page.locator('.zoom-links a:visible').count(), 2);
  }
  await page.click('#inspect');
  assert.match(await page.innerText('dialog'), /Claims.fs:8/);
  assert.match(await page.innerText('dialog'), /projection/);
  await page.getByRole('button', { name: 'events' }).click();
  assert.match(await page.innerText('#trace'), /Outgoing.*1/s);
  assert.match(await page.innerText('#trace'), /projection · inferred/);
  assert.match(await page.innerText('#trace'), /Incoming.*0/s);
  await page.keyboard.press('Escape');
  await page.click('#compare');
  await page.click('#next');
  assert.equal(await page.frameLocator('iframe.diagram-frame').locator('p').innerText(), 'sequence-1-save#draft.html');
  assert.equal(await page.frameLocator('#pinned-frame').locator('p').innerText(), 'flow-end-to-end.html');
  await page.click('#compare');
  assert.equal(await page.locator('#pinned-frame:visible').count(), 0);
  await page.fill('#system-filter', 'no results here');
  assert.ok(await page.isDisabled('#next'));
  await page.click('#clear-filters');
  await page.click('#previous');
  await page.click('#focus-stage');
  assert.equal(await page.locator('.catalog-rail:visible').count(), 0);
  await page.keyboard.press('Escape');
  assert.ok(await page.isVisible('.catalog-rail'));
  await page.evaluate(() => localStorage.setItem('canonflow.loupe.cockpit.v1', JSON.stringify({
    activeHref: './b%20%231/flow-end-to-end.html', activeLabel: 'Spoofed', query: [], zoom: 42
  })));
  await page.reload();
  assert.doesNotMatch(await page.innerText('#active-view-label'), /Spoofed/);
  assert.equal(await page.inputValue('#system-filter'), '');
  assert.equal(await page.inputValue('#zoom-filter'), 'all');
  await page.setViewportSize({ width: 320, height: 720 });
  await page.click('#compare');
  await page.click('#next');
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
  atlas('c', ['workbench.html']);
  generate();
  await page.evaluate(() => localStorage.clear());
  await page.reload();
  assert.equal(await page.innerText('#total'), '2 systems · 2 projects');
  assert.ok(await page.isHidden('.diagram-frame'));
  await page.click('[data-metric="endpoints"]');
  assert.equal(await page.innerText('#total'), '2 systems · 4 endpoints');
  await page.click('[data-metric="resources"]');
  assert.equal(await page.innerText('#total'), '2 systems · 2 resources');
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
  await page.selectOption('#zoom-filter', 'L3');
  assert.equal(await page.innerText('#total'), '1 system · 1 resource');
  await page.locator('#estate-rows button').click();
  assert.equal(await page.frameLocator('iframe.diagram-frame').locator('p').innerText(), 'workbench.html');
  await page.click('#clear-filters');
  await page.click('#overview button');
  assert.ok(await page.isVisible('#estate'));
  await page.click('#next');
  assert.equal(await page.frameLocator('iframe.diagram-frame').locator('p').innerText(), 'flow-end-to-end.html');
  assert.deepEqual(errors, []);
  console.log('PASS offline CLI gallery, receipt scope, escaping, evidence, compare, focus, recovery, storage and reflow');
} finally {
  await browser?.close();
  rmSync(dir, { recursive: true, force: true });
}
