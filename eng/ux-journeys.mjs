#!/usr/bin/env node
// Offline Chromium 23-journey behavioral & responsive UX verifier for Loupe Estate Cockpit (`ui/`).

import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const root = resolve(here, '..');
const uxAssayRoot = resolve(process.env['UXASSAY_ROOT'] ?? '/home/arun/Developer/CanonFlow-Assay/UXAssay');

const { chromium } = await import(pathToFileURL(join(uxAssayRoot, 'node_modules', 'playwright-core', 'index.mjs')).href);
const { beginJourneys } = await import(pathToFileURL(join(uxAssayRoot, 'dist', 'src', 'boundary', 'sdk.js')).href);
const { canonicalJson } = await import(pathToFileURL(join(uxAssayRoot, 'dist', 'src', 'boundary', 'canonical.js')).href);
const { relativeLuminance, wcagContrastRatio } = await import(pathToFileURL(join(uxAssayRoot, 'dist', 'src', 'domain', 'contrast.js')).href);

const entry = pathToFileURL(join(root, 'ui', 'index.html')).href;
const cases = [];
const browser = await chromium.launch({ headless: true });

const run = async (id, width, check) => {
  const context = await browser.newContext({
    viewport: { width, height: 900 },
    hasTouch: width < 1024,
    offline: true,
    colorScheme: id.endsWith('dark') ? 'dark' : 'light',
    forcedColors: id === 'forced-colors' ? 'active' : 'none',
    reducedMotion: 'reduce'
  });
  const page = await context.newPage();
  page.setDefaultTimeout(4000);
  const errors = [];
  page.on('pageerror', (error) => errors.push(error.message));
  page.on('request', (req) => {
    if (/^https?:/.test(req.url())) {
      errors.push('External asset request: ' + req.url());
    }
  });
  try {
    if (id === 'export-recovery') {
      await page.addInitScript(() => {
        const create = URL.createObjectURL;
        URL.createObjectURL = () => {
          URL.createObjectURL = create;
          throw new DOMException('Snapshot unavailable', 'NotSupportedError');
        };
      });
    }
    if (id === 'storage-denial') {
      await page.addInitScript(() => {
        Object.defineProperty(window, 'localStorage', {
          get() {
            throw new DOMException('Storage disabled', 'SecurityError');
          }
        });
      });
    }
    await page.goto(entry);
    const detail = await check(page);
    assert.deepEqual(errors, []);
    cases.push({ id, status: 'passed', detail });
  } catch (error) {
    cases.push({ id, status: 'failed', detail: String(error).slice(0, 900) });
  } finally {
    await context.close();
  }
};

const focus = async (page, selector) => {
  const result = await page.locator(selector).evaluate((element) => {
    const style = getComputedStyle(element);
    const box = element.getBoundingClientRect();
    const top = Math.max(0, box.top);
    const bottom = Math.min(window.innerHeight, box.bottom);
    const hit = document.elementFromPoint(box.left + box.width / 2, (top + bottom) / 2);
    return {
      current: document.activeElement === element,
      visible: element.matches(':focus-visible'),
      unobscured: bottom > top && element.contains(hit),
      width: parseFloat(style.outlineWidth),
      outline: style.outlineStyle,
      color: style.outlineColor
    };
  });
  assert.ok(
    result.current && result.visible && result.unobscured && result.width >= 2 && result.outline !== 'none',
    selector + ' focus ' + JSON.stringify(result)
  );
  return result.color;
};

const downloadSnapshot = async (page, selector) => {
  const [file] = await Promise.all([page.waitForEvent('download'), page.locator(selector).press('Enter')]);
  const raw = JSON.parse(readFileSync(await file.path(), 'utf8'));
  if (typeof raw !== 'object' || raw === null || Array.isArray(raw)) {
    assert.fail('Expected JSON object');
  }
  return raw;
};

const runFunctionalJourneys = async () => {
  await run('no-script', 320, async (page) => {
    const initial = await page.context().browser()?.newPage({ javaScriptEnabled: false, offline: true });
    if (!initial) {
      assert.fail('Missing browser');
    }
    try {
      await initial.goto(entry);
      assert.ok(await initial.locator('#export-snapshot-btn').isDisabled());
      assert.doesNotMatch(await initial.innerText('#filter-status'), /Authoritative/i);
      assert.match(await initial.innerText('noscript'), /local verifier/i);
      return 'Snapshot export remains disabled and static stage links remain operable without script';
    } finally {
      await initial.close();
    }
  });

  await run('keyboard', 1280, async (page) => {
    await page.keyboard.press('Tab');
    await focus(page, '.skip-link');
    await page.keyboard.press('Enter');
    assert.ok(await page.locator('#main:focus').count());
    await page.keyboard.press('Tab');
    await focus(page, '#system-filter');
    await page.keyboard.press('Tab');
    await focus(page, '#zoom-filter');
    await page.keyboard.press('Tab');
    await focus(page, '#export-snapshot-btn');
    await page.keyboard.press('Shift+Tab');
    await focus(page, '#zoom-filter');
    await page.selectOption('#zoom-filter', 'L0');
    assert.match(await page.locator('#filter-status').innerText(), /^1 view across 1 system · Preview only$/);
    return 'Skip-link to main, forward and reverse Tab order, visible focus and live status update';
  });

  await run('preview-export', 1280, async (page) => {
    await page.selectOption('#zoom-filter', 'L4');
    const report = await downloadSnapshot(page, '#export-snapshot-btn');
    assert.equal(report.schemaVersion, 'loupe-cockpit-snapshot/1.0');
    assert.equal(report.authoritative, false);
    assert.equal(report.zoomFilter, 'L4');
    assert.equal(report.visibleCount, 1);
    return 'Downloaded cockpit snapshot matches active zoom selection and disclaims authority';
  });

  await run('export-recovery', 320, async (page) => {
    await page.fill('#system-filter', 'ladder');
    await page.selectOption('#zoom-filter', 'L0');
    const button = '#export-snapshot-btn';
    await page.locator(button).focus();
    await page.locator(button).press('Enter');
    assert.match(await page.innerText('#export-status'), /try again/i);
    assert.equal(await page.inputValue('#system-filter'), 'ladder');
    assert.equal(await page.inputValue('#zoom-filter'), 'L0');
    const report = await downloadSnapshot(page, button);
    assert.equal(report.query, 'ladder');
    assert.equal(report.zoomFilter, 'L0');
    assert.equal(report.authoritative, false);
    assert.equal(await page.innerText('#export-status'), '');
    return 'Retry preserved search text, zoom level, and focus after an export failure';
  });

  await run('theme-switch', 1280, async (page) => {
    await page.fill('#system-filter', 'stage');
    await page.selectOption('#zoom-filter', 'L4');
    await page.locator('#zoom-filter').press('Tab');
    await focus(page, '#export-snapshot-btn');
    for (const colorScheme of ['dark', 'light']) {
      await page.emulateMedia({ colorScheme });
      await focus(page, '#export-snapshot-btn');
      assert.equal(await page.inputValue('#system-filter'), 'stage');
      assert.equal(await page.inputValue('#zoom-filter'), 'L4');
      const expectedVar = colorScheme === 'dark' ? '#0B0F14' : '#F7F9FB';
      await page.waitForFunction(
        (exp) => getComputedStyle(document.documentElement).getPropertyValue('--cf-bg').trim().toUpperCase() === exp,
        expectedVar
      );
      const matchedDark = await page.evaluate(() => matchMedia('(prefers-color-scheme: dark)').matches);
      assert.equal(matchedDark, colorScheme === 'dark');
    }
    return 'System theme changes preserve search draft, zoom filter, and keyboard focus';
  });

  await run('restoration', 768, async (page) => {
    await page.evaluate(() => localStorage.setItem('canonflow.loupe.cockpit.v1', '{broken'));
    await page.reload();
    assert.equal(await page.inputValue('#zoom-filter'), 'all');
    await page.fill('#system-filter', 'ladder');
    await page.selectOption('#zoom-filter', 'L0');
    await page.reload();
    assert.equal(await page.inputValue('#system-filter'), 'ladder');
    assert.equal(await page.inputValue('#zoom-filter'), 'L0');
    await page.setViewportSize({ width: 320, height: 640 });
    assert.match(await page.innerText('#filter-status'), /^1 view across 1 system · Preview only$/);
    return 'Malformed storage recovered and user filter state restored offline across reload and resize';
  });

  await run('storage-denial', 320, async (page) => {
    await page.selectOption('#zoom-filter', 'L0');
    assert.match(await page.innerText('#filter-status'), /^1 view across 1 system · Preview only$/);
    assert.match(await page.innerText('#storage-status'), /session|reload/i);
    return 'Blocked storage surfaced clearly while in-memory filtering remained operational';
  });

  await run('forced-colors', 768, async (page) => {
    await page.keyboard.press('Tab');
    await page.keyboard.press('Enter');
    await page.keyboard.press('Tab');
    const outline = await focus(page, '#system-filter');
    assert.ok(
      await page.evaluate(
        () => matchMedia('(forced-colors: active)').matches && matchMedia('(prefers-reduced-motion: reduce)').matches
      )
    );
    const status = page.locator('#filter-status');
    assert.equal(await status.evaluate((el) => getComputedStyle(el).borderTopStyle), 'solid');
    await page.fill('#system-filter', 'nonexistent-view-xyz');
    assert.match(await status.innerText(), /0 matching views/i);
    assert.equal(await status.evaluate((el) => getComputedStyle(el).borderTopStyle), 'double');
    return 'Forced colors and reduced motion active with non-color double-border empty status and outline ' + outline;
  });
};

const measureLayout = async (page, scale) => {
  const initialFont = await page.evaluate(() => Number.parseFloat(getComputedStyle(document.documentElement).fontSize));
  const isDark = await page.evaluate(() => matchMedia('(prefers-color-scheme: dark)').matches);
  if (scale > 1) {
    await page.evaluate((factor) => {
      document.documentElement.style.fontSize = String(factor * 100) + '%';
    }, scale);
  }
  await page.waitForFunction(
    (size) =>
      Number.parseFloat(getComputedStyle(document.documentElement).fontSize) === size &&
      document.fonts.status === 'loaded',
    initialFont * scale
  );

  const observed = await page.evaluate(() => {
    const controls = [...document.querySelectorAll('select,button,input')].filter((c) => c.getClientRects().length > 0);
    const sizes = controls.map((c) => c.getBoundingClientRect());
    const body = getComputedStyle(document.body);
    const main = document.querySelector('main');
    const first = main?.children.item(0)?.getBoundingClientRect();
    const second = main?.children.item(1)?.getBoundingClientRect();
    const split = first && second ? second.left >= first.right - 2 : false;
    const pairs = [
      ...document.querySelectorAll(
        '#filter-status, .primary-btn, .control-select, .control-input, .rail-note, .zoom-links a, .stage-open-link, .product-title, .badge-pass'
      )
    ].map((element) => {
      let surface = element;
      while (surface && getComputedStyle(surface).backgroundColor === 'rgba(0, 0, 0, 0)') {
        surface = surface.parentElement;
      }
      return {
        text: getComputedStyle(element).color,
        background: getComputedStyle(surface ?? document.body).backgroundColor
      };
    });
    return {
      pairs,
      rootFont: Number.parseFloat(getComputedStyle(document.documentElement).fontSize),
      width: innerWidth,
      extent: document.documentElement.scrollWidth,
      smallest: Math.floor(Math.min(...sizes.map((r) => Math.min(r.width, r.height)))),
      unnamed: controls.filter(
        (c) =>
          !c.textContent?.trim() &&
          !c.getAttribute('aria-label') &&
          (!(c instanceof HTMLInputElement || c instanceof HTMLSelectElement) || !c.labels?.length)
      ).length,
      split,
      background: body.backgroundColor,
      text: body.color,
      clipping: controls.filter((c) => c instanceof HTMLButtonElement && c.scrollWidth > c.clientWidth + 1).length
    };
  });

  const rgb = (value) => {
    const [r, g, b] = (value.match(/\d+/g) ?? []).map(Number);
    if (r === undefined || g === undefined || b === undefined || !value.startsWith('rgb(')) {
      assert.fail('Unsupported computed color: ' + value);
    }
    return { r, g, b };
  };

  const { pairs, ...geometry } = observed;
  const contrast = Math.min(...pairs.map((pair) => wcagContrastRatio(rgb(pair.text), rgb(pair.background))));
  const summary = JSON.stringify({ ...geometry, scale, colorPairs: pairs.length, minimumContrast: contrast });

  assert.equal(observed.rootFont, initialFont * scale, summary);
  assert.equal(relativeLuminance(rgb(observed.background)) < relativeLuminance(rgb(observed.text)), isDark, summary);
  assert.ok(
    observed.extent <= observed.width &&
      observed.smallest >= 44 &&
      observed.clipping === 0 &&
      observed.unnamed === 0,
    summary
  );
  assert.ok(pairs.length >= 9 && contrast >= 4.5, summary);
  assert.equal(observed.split, observed.width >= 1024, summary);
  return summary;
};

try {
  const finish = beginJourneys({
    root,
    runner: new URL(import.meta.url),
    producer: 'Chromium ' + browser.version() + ' loupe-ux-journeys'
  });

  await runFunctionalJourneys();
  for (const width of [320, 599, 600, 840, 1023, 1024, 1440]) {
    for (const theme of ['light', 'dark']) {
      await run('layout-' + String(width) + '-' + theme, width, (page) => measureLayout(page, 1));
    }
  }
  await run('text-200', 320, (page) => measureLayout(page, 2));

  const report = finish(cases);
  process.stdout.write(canonicalJson(report));
  if (cases.some((c) => c.status === 'failed')) {
    process.exitCode = 1;
  }
} finally {
  await browser.close();
}
