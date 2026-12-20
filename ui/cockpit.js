(() => {
  const STORAGE_KEY = 'canonflow.loupe.cockpit.v1';
  const ALLOWED_ZOOMS = ['all', 'L4', 'L0', 'L1', 'L2', 'L3'];

  const decodeSavedState = (rawText) => {
    if (typeof rawText !== 'string' || rawText.length === 0) {
      return { query: '', zoom: 'all', activeHref: '' };
    }
    try {
      const parsed = JSON.parse(rawText);
      if (typeof parsed !== 'object' || parsed === null || Array.isArray(parsed)) {
        return { query: '', zoom: 'all', activeHref: '' };
      }
      const query = typeof parsed.query === 'string' ? parsed.query.slice(0, 120) : '';
      const zoom =
        typeof parsed.zoom === 'string' && ALLOWED_ZOOMS.includes(parsed.zoom)
          ? parsed.zoom
          : 'all';
      const activeHref =
        typeof parsed.activeHref === 'string' && parsed.activeHref.startsWith('./')
          ? parsed.activeHref
          : '';
      return { query, zoom, activeHref };
    } catch {
      return { query: '', zoom: 'all', activeHref: '' };
    }
  };

  const readPersisted = () => {
    try {
      return { ok: true, state: decodeSavedState(localStorage.getItem(STORAGE_KEY)) };
    } catch {
      return {
        ok: false,
        state: { query: '', zoom: 'all', activeHref: '' }
      };
    }
  };

  const persistState = (next) => {
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(next));
      return true;
    } catch {
      return false;
    }
  };

  const init = () => {
    const searchInput = document.getElementById('system-filter');
    const zoomSelect = document.getElementById('zoom-filter');
    const exportBtn = document.getElementById('export-snapshot-btn');
    const filterStatus = document.getElementById('filter-status');
    const storageStatus = document.getElementById('storage-status');
    const exportStatus = document.getElementById('export-status');
    const emptyState = document.getElementById('empty-filter-state');
    const activeLabelEl = document.getElementById('active-view-label');
    const openLink = document.getElementById('open-standalone-link');
    const frame = document.querySelector('iframe.diagram-frame');

    if (
      !(searchInput instanceof HTMLInputElement) ||
      !(zoomSelect instanceof HTMLSelectElement) ||
      !(exportBtn instanceof HTMLButtonElement) ||
      !filterStatus ||
      !storageStatus ||
      !exportStatus ||
      !emptyState ||
      !activeLabelEl ||
      !(openLink instanceof HTMLAnchorElement) ||
      !(frame instanceof HTMLIFrameElement)
    ) {
      return;
    }

    const linkNodes = Array.from(document.querySelectorAll('.zoom-links a'));
    const cardNodes = Array.from(document.querySelectorAll('details.system-card'));

    const byId = (id) => document.getElementById(id);
    const previous = byId('previous');
    const next = byId('next');
    const clear = byId('clear-filters');
    const compare = byId('compare');
    const pinned = byId('pinned');
    const pinFrame = byId('pinned-frame');
    const inspect = byId('inspect');
    const inspector = byId('inspector');
    const focus = byId('focus-stage');
    const rail = document.querySelector('.catalog-rail');
    const tools = document.querySelector('.tools');
    const guide = byId('guide');
    const estate = byId('estate');
    const overview = byId('overview');
    const inventory = cardNodes.map((card) => ({
      card,
      name: card.dataset.system,
      projects: Number(card.dataset.projects),
      endpoints: Number(card.dataset.endpoints),
      resources: Number(card.dataset.resources),
      stores: card.dataset.stores
    }));
    const hasOverview = inventory.length > 1;
    let selectedMetric = 'projects';
    const metrics = Array.from(estate.querySelectorAll('[data-metric]'));
    function chart(metric) {
      selectedMetric = metric;
      const systems = inventory.filter((system) => !system.card.hidden);
      const maximum = systems.reduce((n, system) => Math.max(n, system[metric]), 1);
      const list = byId('estate-rows');
      list.replaceChildren();
      for (const button of metrics) {
        button.setAttribute('aria-pressed', String(button.dataset.metric === metric));
      }
      for (const system of systems) {
        const row = document.createElement('li');
        const open = document.createElement('button');
        open.type = 'button';
        open.textContent = system.name;
        open.addEventListener('click', () => {
          select(system.card.querySelector('.zoom-links li:not([hidden]) a'));
          openLink.focus();
        });
        const bar = document.createElement('meter');
        bar.max = maximum;
        bar.value = system[metric];
        bar.setAttribute('aria-label', system.name + ' ' + metric);
        const value = document.createElement('strong');
        value.textContent = String(system[metric]);
        const stores = document.createElement('small');
        stores.textContent = system.stores || 'No store recorded';
        row.append(open, bar, value, stores);
        list.append(row);
      }
      const sum = systems.reduce((n, system) => n + system[metric], 0);
      byId('total').textContent = systems.length === 0 ? 'No matching systems'
        : systems.length + (systems.length === 1 ? ' system · ' : ' systems · ')
          + sum + ' ' + (sum === 1 ? metric.slice(0, -1) : metric);
    }
    if (hasOverview) {
      overview.hidden = false;
      for (const button of metrics) button.addEventListener('click', () => chart(button.dataset.metric));
    }
    const searchable = cardNodes.map((card) => ({
      card,
      text: [card.dataset.system, card.querySelector('.system-stats')?.textContent,
        card.querySelector('.evidence')?.textContent].join(' ').toLowerCase(),
      links: Array.from(card.querySelectorAll('.zoom-links a'))
    }));
    let visible = [];
    const loaded = readPersisted();
    searchInput.value = loaded.state.query;
    zoomSelect.value = loaded.state.zoom;

    let currentHref = frame.getAttribute('src') || './welcome.html';
    let currentLabel = activeLabelEl.textContent || 'Default stage view';

    const findMatchingLink = (href) =>
      linkNodes.find((a) => a instanceof HTMLAnchorElement && a.getAttribute('href') === href);

    const setActiveLink = (href) => {
      const summary = hasOverview && href === '';
      estate.hidden = !summary;
      frame.hidden = summary;
      openLink.hidden = summary;
      compare.hidden = summary;
      inspect.hidden = summary;
      overview.hidden = !hasOverview || summary;
      const matched = findMatchingLink(href);
      for (const node of linkNodes) {
        if (node instanceof HTMLAnchorElement) {
          const isMatch = node === matched;
          node.classList.toggle('is-active', isMatch);
          if (isMatch) {
            node.setAttribute('aria-current', 'true');
          } else {
            node.removeAttribute('aria-current');
          }
        }
      }
      if (matched instanceof HTMLAnchorElement) {
        currentHref = matched.getAttribute('href') || currentHref;
        const sys = matched.getAttribute('data-system') || 'Loupe';
        const txt = (matched.querySelector('span')?.textContent || '').trim();
        currentLabel = `${sys} · ${txt}`;
        const parentCard = matched.closest('details.system-card');
        if (parentCard instanceof HTMLDetailsElement) {
          parentCard.open = true;
        }
      } else if (summary) {
        currentHref = '';
        currentLabel = 'Estate overview';
      } else if (href === guide.getAttribute('href')) {
        currentHref = href;
        currentLabel = 'Loupe stage guide';
      }
      activeLabelEl.textContent = currentLabel;
      openLink.setAttribute('href', currentHref);
      inspect.disabled = !matched;
      updateNavigation();
    };

    function updateNavigation() {
      const index = visible.indexOf(findMatchingLink(currentHref));
      previous.disabled = index <= 0;
      next.disabled = index + 1 >= visible.length;
    }

    const save = () => {
      const saved = persistState({
        query: searchInput.value.trim(), zoom: zoomSelect.value, activeHref: currentHref
      });
      storageStatus.textContent = saved && loaded.ok
        ? ''
        : 'Storage unavailable. Selections stay active in this session and reset on reload.';
    };

    const select = (link) => {
      const href = link.getAttribute('href');
      if (link !== guide && !findMatchingLink(href)) return;
      frame.setAttribute('src', href);
      setActiveLink(href);
      save();
    };

    if (findMatchingLink(loaded.state.activeHref)) {
      frame.setAttribute('src', loaded.state.activeHref);
      setActiveLink(loaded.state.activeHref);
    } else {
      setActiveLink(hasOverview ? '' : currentHref);
    }

    overview.querySelector('button').addEventListener('click', () => {
      if (!pinned.hidden) compare.click();
      frame.setAttribute('src', guide.getAttribute('href'));
      setActiveLink('');
      save();
      metrics.find((button) => button.getAttribute('aria-pressed') === 'true').focus();
    });

    const applyFilters = () => {
      const rawQuery = searchInput.value.trim();
      const needle = rawQuery.toLowerCase();
      const zoomKey = ALLOWED_ZOOMS.includes(zoomSelect.value) ? zoomSelect.value : 'all';

      visible = [];
      let systems = 0;
      for (const { card, text, links } of searchable) {
        const matchesSystem = text.includes(needle);
        let count = 0;
        for (const link of links) {
          const show = (zoomKey === 'all' || link.dataset.zoom === zoomKey)
            && (matchesSystem || link.textContent.toLowerCase().includes(needle));
          link.closest('li').hidden = !show;
          if (show) {
            count += 1;
            visible.push(link);
          }
        }
        card.hidden = count === 0;
        if (count > 0) {
          systems += 1;
          if (needle || zoomKey !== 'all') card.open = true;
        }
      }
      if (hasOverview) chart(selectedMetric);
      const empty = visible.length === 0;
      emptyState.hidden = !empty;
      byId('reset').hidden = !searchInput.value && zoomKey === 'all';
      filterStatus.classList.toggle('is-empty', empty);
      const summary = visible.length === 1 ? '1 view' : visible.length + ' views';
      filterStatus.textContent = empty
        ? '0 matching views · Preview only'
        : summary + ' across ' + systems + (systems === 1 ? ' system' : ' systems') + ' · Preview only';
      updateNavigation();
      save();
      exportStatus.classList.remove('is-error');
      exportStatus.textContent = '';
    };

    for (const link of [...linkNodes, guide]) {
      link.addEventListener('click', (event) => {
        if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        event.preventDefault();
        select(link);
        if (matchMedia('(max-width: 1023px)').matches) {
          byId('stage-region').scrollIntoView();
          openLink.focus({ preventScroll: true });
        }
      });
    }

    const step = (delta) => {
      const target = visible[visible.indexOf(findMatchingLink(currentHref)) + delta];
      if (target) select(target);
    };
    previous.addEventListener('click', () => step(-1));
    next.addEventListener('click', () => step(1));
    clear.addEventListener('click', () => {
      searchInput.value = '';
      zoomSelect.value = 'all';
      applyFilters();
      searchInput.focus();
    });
    const trace = byId('trace');
    const facts = byId('facts');
    const showResource = (id) => {
      const resources = new Map(Array.from(facts.querySelectorAll('[data-resource]'),
        (button) => [button.dataset.resource, button]));
      const resource = resources.get(id);
      if (!resource) return;
      const edges = Array.from(facts.querySelectorAll('[data-from]'), (node) => ({
        from: node.dataset.from,
        to: node.dataset.to,
        description: node.parentElement.lastChild.textContent
      }));
      const { incoming, outgoing } = loupeLineage(edges, id);
      const heading = document.createElement('h3');
      heading.tabIndex = -1;
      heading.textContent = resource.textContent;
      const source = document.createElement('p');
      source.textContent = resource.closest('li').querySelector('code').textContent;
      trace.replaceChildren(heading, source);
      for (const [name, links, key] of [['Incoming', incoming, 'from'], ['Outgoing', outgoing, 'to']]) {
        const label = document.createElement('h4');
        label.textContent = name + ' · ' + links.length;
        trace.append(label);
        for (const link of links) {
          const line = document.createElement('p');
          const neighbor = resources.get(link[key]);
          line.append(neighbor ? neighbor.cloneNode(true) : link[key], ' · ', link.description);
          trace.append(line);
        }
      }
      trace.hidden = false;
      heading.focus();
      trace.scrollIntoView({ block: 'nearest' });
    };
    inspector.addEventListener('click', (event) => {
      const button = event.target.closest('[data-resource]');
      if (button) showResource(button.dataset.resource);
    });
    inspect.addEventListener('click', () => {
      const link = findMatchingLink(currentHref);
      const evidence = link?.closest('.system-card')?.querySelector('.evidence');
      byId('evidence-heading').textContent = link?.dataset.system ?? 'System evidence';
      trace.hidden = true;
      trace.replaceChildren();
      facts.replaceChildren();
      if (evidence?.textContent.trim()) {
        for (const child of evidence.childNodes) facts.append(child.cloneNode(true));
      } else {
        facts.textContent = 'The receipt has no supporting details.';
      }
      inspector.showModal();
    });
    compare.addEventListener('click', () => {
      const pin = pinned.hidden;
      if (pin) {
        pinFrame.setAttribute('src', currentHref);
        byId('pin-label').textContent = 'Pinned · ' + currentLabel;
      } else {
        pinFrame.removeAttribute('src');
      }
      pinned.hidden = !pin;
      compare.setAttribute('aria-pressed', String(pin));
      compare.textContent = pin ? 'End comparison' : 'Compare';
      byId('compare-hint').textContent = pin ? 'View pinned. Select another diagram to compare.' : '';
    });
    const setFocus = (enabled) => {
      rail.hidden = enabled;
      byId('main').classList.toggle('focused', enabled);
      focus.setAttribute('aria-pressed', String(enabled));
      focus.textContent = enabled ? 'Show systems' : 'Focus';
    };
    focus.addEventListener('click', () => setFocus(!rail.hidden));
    document.addEventListener('keydown', (event) => {
      if (event.key === 'Escape' && rail.hidden && !inspector.open) setFocus(false);
    });
    document.querySelectorAll('a[href="#main"]').forEach((link) => {
      link.addEventListener('click', () => setFocus(false));
    });
    tools.hidden = false;
    searchInput.addEventListener('input', applyFilters);
    zoomSelect.addEventListener('change', applyFilters);

    exportBtn.addEventListener('click', () => {
      const visibleItems = visible
        .map((a) => ({
          system: a.getAttribute('data-system') || 'Loupe',
          zoom: a.getAttribute('data-zoom') || 'L0',
          label: (a.querySelector('span')?.textContent || '').trim(),
          href: a.getAttribute('href') || ''
        }));

      const payload = JSON.stringify(
        {
          schemaVersion: 'loupe-cockpit-snapshot/1.0',
          authoritative: false,
          note: 'Interactive cockpit selection snapshot. Run loupe and Assay verifiers for authoritative receipts.',
          query: searchInput.value.trim(),
          zoomFilter: zoomSelect.value,
          activeHref: currentHref,
          activeLabel: currentLabel,
          visibleCount: visibleItems.length,
          views: visibleItems
        },
        null,
        2
      );

      try {
        const url = URL.createObjectURL(new Blob([payload], { type: 'application/json' }));
        try {
          const dl = document.createElement('a');
          dl.href = url;
          dl.download = 'loupe-cockpit-snapshot.json';
          dl.click();
          exportStatus.classList.remove('is-error');
          exportStatus.textContent = '';
        } finally {
          URL.revokeObjectURL(url);
        }
      } catch {
        exportStatus.classList.add('is-error');
        exportStatus.textContent =
          'Snapshot download failed. Check browser download permissions and try again.';
      }
    });

    applyFilters();
    exportBtn.disabled = false;
  };

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', init, { once: true });
  } else {
    init();
  }
})();
