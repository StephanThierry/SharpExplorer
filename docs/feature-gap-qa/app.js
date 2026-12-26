/* SharpExplorer vs rustyfiles — Interactive Q&A App Controller */
(function () {
  var STORAGE_KEY = 'sharpexplorer-gap-qa-v2';
  var CAN_SYNC = !!(window.location && (window.location.protocol === 'http:' || window.location.protocol === 'https:') && typeof window.fetch === 'function');
  var syncTimer = null;
  var CATS = window.SE_CATEGORIES || [];
  var FEATURES = window.SE_FEATURES || [];
  var DEMOS = window.SE_DEMOS || {};
  var IMPLS = window.SE_IMPLEMENTATIONS || {};

  var state = {
    theme: 'dark',
    viewMode: 'studio',
    scope: 'all',
    status: 'all',
    priority: 'all',
    triage: 'all',
    hideCompleted: true,
    search: '',
    matrixCat: 'all',
    matrixStatus: 'all',
    matrixPriority: 'all',
    selectedId: FEATURES[0] ? FEATURES[0].id : null,
    anatomyOn: false,
    collapsedCats: {},
    decisions: {},
    exportFmt: 'markdown',
    exportAnsweredOnly: false
  };

  function loadState() {
    try {
      var raw = localStorage.getItem(STORAGE_KEY);
      if (!raw) return;
      var parsed = JSON.parse(raw);
      if (parsed && (parsed.theme === 'dark' || parsed.theme === 'light')) state.theme = parsed.theme;
      if (parsed && typeof parsed.hideCompleted === 'boolean') state.hideCompleted = parsed.hideCompleted;
      if (parsed && parsed.decisions && typeof parsed.decisions === 'object') state.decisions = parsed.decisions;
    } catch (_) {}
  }

  function persistLocal() {
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify({
        theme: state.theme,
        hideCompleted: state.hideCompleted,
        decisions: state.decisions
      }));
    } catch (_) {}
  }

  function syncHideCompletedUi() {
    var doneCount = FEATURES.filter(isCompleted).length;
    var cb1 = document.getElementById('hideCompletedToggle');
    var cb2 = document.getElementById('matrixHideCompletedToggle');
    var c1 = document.getElementById('hideCompletedCount');
    var c2 = document.getElementById('matrixHideCompletedCount');
    if (cb1) cb1.checked = state.hideCompleted;
    if (cb2) cb2.checked = state.hideCompleted;
    if (c1) c1.textContent = '(' + doneCount + ')';
    if (c2) c2.textContent = '(' + doneCount + ')';
  }

  function pushDecisionsToServer() {
    if (!CAN_SYNC) return Promise.resolve(false);
    return window.fetch('/api/decisions', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      keepalive: true,
      body: JSON.stringify({
        theme: state.theme,
        decisions: state.decisions,
        updatedAt: new Date().toISOString()
      })
    }).then(function (res) {
      if (!res || !res.ok) return false;
      var hint = document.getElementById('saveHint');
      if (hint) hint.textContent = 'Saved to browser + decisions.json ✓';
      return true;
    }).catch(function () { return false; });
  }

  function scheduleServerSync() {
    if (!CAN_SYNC) return;
    if (syncTimer) clearTimeout(syncTimer);
    syncTimer = setTimeout(function () {
      syncTimer = null;
      pushDecisionsToServer();
    }, 200);
  }

  function saveState() {
    persistLocal();
    if (CAN_SYNC) scheduleServerSync();
  }

  function mergeDecisions(serverDecisions, localDecisions) {
    var merged = {};
    var srcServer = (serverDecisions && typeof serverDecisions === 'object') ? serverDecisions : {};
    var srcLocal = (localDecisions && typeof localDecisions === 'object') ? localDecisions : {};
    Object.keys(srcServer).forEach(function (k) {
      var sv = srcServer[k];
      if (sv && typeof sv === 'object') {
        merged[k] = {
          priority: sv.priority || null,
          designAnswer: sv.designAnswer || null,
          implId: sv.implId || null,
          implemented: !!sv.implemented,
          note: typeof sv.note === 'string' ? sv.note : ''
        };
      }
    });
    Object.keys(srcLocal).forEach(function (k) {
      var lv = srcLocal[k];
      if (!lv || typeof lv !== 'object') return;
      var cur = merged[k] || { priority: null, designAnswer: null, implId: null, implemented: false, note: '' };
      var hasLocalNote = typeof lv.note === 'string' && lv.note.trim().length > 0;
      merged[k] = {
        priority: lv.priority || cur.priority || null,
        designAnswer: lv.designAnswer || cur.designAnswer || null,
        implId: lv.implId || cur.implId || null,
        implemented: !!(lv.implemented || cur.implemented),
        note: hasLocalNote ? lv.note : (cur.note || '')
      };
    });
    return merged;
  }

  function syncOnLoad() {
    if (!CAN_SYNC) return;
    window.fetch('/api/decisions', { cache: 'no-store' })
      .then(function (res) {
        if (!res || !res.ok) return null;
        return res.json();
      })
      .then(function (data) {
        var serverDecs = (data && data.decisions && typeof data.decisions === 'object') ? data.decisions : {};
        state.decisions = mergeDecisions(serverDecs, state.decisions);
        persistLocal();
        updateKpis();
        if (state.viewMode === 'studio') renderStudio(); else renderMatrix();
        return pushDecisionsToServer();
      })
      .catch(function () {});
  }

  function esc(s) {
    return String(s == null ? '' : s)
      .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
  }

  var toastTimer = null;
  function toast(msg) {
    var t = document.getElementById('toast');
    if (!t) return;
    t.textContent = msg;
    t.classList.add('show');
    if (toastTimer) clearTimeout(toastTimer);
    toastTimer = setTimeout(function () { t.classList.remove('show'); }, 2200);
  }

  function getDecision(id) {
    if (!state.decisions[id]) state.decisions[id] = { priority: null, designAnswer: null, implId: null, implemented: false, note: '' };
    if (typeof state.decisions[id].implId === 'undefined') state.decisions[id].implId = null;
    if (typeof state.decisions[id].implemented === 'undefined') state.decisions[id].implemented = false;
    return state.decisions[id];
  }

  function getShippedImpl(f) {
    var list = IMPLS[f.id] || [];
    return list.find(function (x) { return !!x.implemented; }) || null;
  }

  function getChosenImpl(f) {
    var list = IMPLS[f.id] || [];
    var d = state.decisions[f.id];
    if (d && d.implId) return list.find(function (x) { return x.id === d.implId; }) || null;
    if (f.status === 'fixed-recent') return getShippedImpl(f);
    return null;
  }

  function isCompleted(f) {
    var d = state.decisions[f.id];
    return f.status === 'fixed-recent' || !!(d && d.implemented);
  }

  function isAnswered(id) {
    var d = state.decisions[id];
    return !!(d && (d.priority || d.designAnswer || d.implId || d.implemented || (d.note && d.note.trim())));
  }

  function statusLabel(st) {
    if (st === 'missing') return 'Missing';
    if (st === 'partial') return 'Partial';
    if (st === 'bug-unwired') return 'Unwired / Bug';
    if (st === 'fixed-recent') return 'Recently Fixed ✓';
    return st;
  }

  function catIcon(catId) {
    var map = {
      'tabs-nav': 'tabs',
      'views-visuals': 'split',
      'search-index': 'search',
      'file-ops': 'zap',
      'shell-interop': 'mouseRight',
      'archives': 'archive',
      'preview-media': 'image',
      'utilities-remote': 'globe',
      'settings-platform': 'sliders',
      'extended-ecosystem': 'shield'
    };
    return map[catId] || 'folder';
  }

  function renderConceptBar(f) {
    var V = window.SE_VIZ;
    if (!V || typeof V.flow !== 'function') return '';
    var steps = Array.isArray(f.visualConcept) && f.visualConcept.length
      ? f.visualConcept
      : f.visualElements.slice(0, 4).map(function (v, idx) {
          var tone = idx === 0 ? '' : (idx === f.visualElements.length - 1 ? 'green' : (idx === 1 ? 'amber' : 'purple'));
          return {
            icon: idx === 0 ? catIcon(f.category) : (v.name.toLowerCase().indexOf('drag') >= 0 ? 'mouseRight' : v.name.toLowerCase().indexOf('search') >= 0 ? 'search' : v.name.toLowerCase().indexOf('hash') >= 0 || v.name.toLowerCase().indexOf('verify') >= 0 ? 'shield' : v.name.toLowerCase().indexOf('tab') >= 0 ? 'tabs' : v.name.toLowerCase().indexOf('recycle') >= 0 || v.name.toLowerCase().indexOf('delete') >= 0 ? 'trash' : idx === f.visualElements.length - 1 ? 'check' : 'zap'),
            tone: f.status === 'fixed-recent' && idx === 0 ? 'green' : tone,
            title: v.name,
            sub: v.target
          };
        });
    return '<div class="viz-concept-bar">' +
      '<div style="font-size:10px;font-weight:750;text-transform:uppercase;letter-spacing:0.05em;color:var(--muted);margin-bottom:6px;display:flex;align-items:center;gap:6px">' +
      V.ico(catIcon(f.category), 12, 'var(--accent)') + ' How this feature works visually' +
      (f.status === 'fixed-recent' ? '<span class="mock-pill green" style="margin-left:auto">Shipped in workspace</span>' : '') +
      '</div>' +
      V.flow(steps) +
    '</div>';
  }

  function catName(id) {
    var c = CATS.find(function (x) { return x.id === id; });
    return c ? c.name : id;
  }

  function applyTheme() {
    document.documentElement.setAttribute('data-theme', state.theme);
    var sun = document.getElementById('themeIconSun');
    var moon = document.getElementById('themeIconMoon');
    if (sun && moon) {
      sun.classList.toggle('hidden', state.theme === 'light');
      moon.classList.toggle('hidden', state.theme === 'dark');
    }
  }

  function getFiltered() {
    var q = state.search.trim().toLowerCase();
    return FEATURES.filter(function (f) {
      if (state.scope !== 'all' && f.scope !== state.scope) return false;
      if (state.status === 'partial-unwired') {
        if (f.status !== 'partial' && f.status !== 'bug-unwired') return false;
      } else if (state.status === 'fixed-recent') {
        if (!isCompleted(f)) return false;
      } else if (state.status !== 'all' && f.status !== state.status) return false;
      if (state.priority !== 'all' && f.priority !== state.priority) return false;
      var d = state.decisions[f.id];
      var ans = isAnswered(f.id);
      if (state.triage === 'unanswered' && ans) return false;
      if (state.triage === 'answered' && !ans) return false;
      if (state.triage === 'impl-chosen' && !(d && d.implId)) return false;
      if (state.triage === 'implemented' && !isCompleted(f)) return false;
      if (state.triage === 'impl-none' && (d && d.implId)) return false;
      var viewingCompletedOnly = (state.status === 'fixed-recent' || state.triage === 'implemented');
      if (state.hideCompleted && !viewingCompletedOnly && isCompleted(f)) return false;
      if (['P0', 'P1', 'P2', 'Skip'].indexOf(state.triage) >= 0 && (!d || d.priority !== state.triage)) return false;
      if (q) {
        var hay = [
          f.title, f.summary, f.id, catName(f.category),
          f.rustyfiles.whatItDoes, (f.rustyfiles.refs || []).join(' '),
          f.sharpExplorer.today, (f.sharpExplorer.missing || []).join(' '),
          (f.sharpExplorer.refs || []).join(' '), f.solution.overview,
          (f.solution.filesToTouch || []).join(' ')
        ].join(' ').toLowerCase();
        if (hay.indexOf(q) < 0) return false;
      }
      return true;
    });
  }

  function updateKpis() {
    var inScopeMissing = FEATURES.filter(function (f) { return f.scope === 'in-scope' && f.status === 'missing'; }).length;
    var partialUnwired = FEATURES.filter(function (f) { return f.status === 'partial' || f.status === 'bug-unwired'; }).length;
    var fixedRecent = FEATURES.filter(isCompleted).length;
    var extended = FEATURES.filter(function (f) { return f.scope === 'extended'; }).length;
    var answered = FEATURES.filter(function (f) { return isAnswered(f.id); }).length;

    document.getElementById('kpiTotal').textContent = FEATURES.length;
    document.getElementById('kpiMissing').textContent = inScopeMissing;
    document.getElementById('kpiPartial').textContent = partialUnwired;
    var kf = document.getElementById('kpiFixed');
    if (kf) kf.textContent = fixedRecent;
    var ke = document.getElementById('kpiExtended');
    if (ke) ke.textContent = extended;
    document.getElementById('progressText').textContent = answered + ' / ' + FEATURES.length;
    document.getElementById('progressDot').classList.toggle('has-progress', answered > 0);
    syncHideCompletedUi();
  }

  function renderSidebar(filtered) {
    var tree = document.getElementById('categoryTree');
    document.getElementById('sidebarCount').textContent = 'Showing ' + filtered.length + ' of ' + FEATURES.length;
    var html = CATS.map(function (c) {
      var items = filtered.filter(function (f) { return f.category === c.id; });
      if (!items.length) return '';
      var col = !!state.collapsedCats[c.id];
      return '<div class="cat-group' + (col ? ' collapsed' : '') + '" data-cat="' + c.id + '">' +
        '<button class="cat-header" type="button" data-cat-toggle="' + c.id + '">' +
          '<span class="cat-header-left"><svg class="cat-chevron" viewBox="0 0 24 24" width="13" height="13" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round"><path d="m6 9 6 6 6-6"/></svg>' +
          '<span class="cat-name">' + esc(c.name) + '</span></span>' +
          '<span class="cat-count">' + items.length + '</span>' +
        '</button>' +
        '<div class="cat-items">' +
          items.map(function (f) {
            var ans = isAnswered(f.id);
            var done = isCompleted(f);
            var V = window.SE_VIZ;
            var active = f.id === state.selectedId;
            return '<button class="feat-item' + (active ? ' active' : '') + (done ? ' is-completed' : '') + '" type="button" data-select="' + f.id + '">' +
              (done
                ? '<span class="feat-done-icon" title="Selected &amp; Implemented">' + (V ? V.ico('check', 11, 'currentColor') : '&#10003;') + '</span>'
                : '<span class="status-dot dot-' + f.status + '" title="' + statusLabel(f.status) + '"></span>') +
              '<span class="feat-item-title">' + f.num + '. ' + esc(f.title) + '</span>' +
              '<span class="feat-item-badges">' +
                (f.scope === 'extended' ? '<span class="mini-tag ext">EXT</span>' : '') +
                (ans && !done ? '<span class="mini-check" title="Answered">&#10003;</span>' : '') +
              '</span></button>';
          }).join('') +
        '</div></div>';
    }).join('');
    tree.innerHTML = html || '<div class="muted" style="padding:14px;text-align:center">No matching categories.</div>';

    tree.querySelectorAll('[data-cat-toggle]').forEach(function (b) {
      b.addEventListener('click', function () {
        var cid = b.dataset.catToggle;
        state.collapsedCats[cid] = !state.collapsedCats[cid];
        renderSidebar(filtered);
      });
    });
    tree.querySelectorAll('[data-select]').forEach(function (b) {
      b.addEventListener('click', function () {
        state.selectedId = b.dataset.select;
        renderStudio();
        var activeEl = tree.querySelector('.feat-item.active');
        if (activeEl && activeEl.scrollIntoView) activeEl.scrollIntoView({ block: 'nearest' });
      });
    });
  }

  function applyAnatomyPins() {
    var mount = document.getElementById('demoMount');
    if (!mount) return;
    mount.querySelectorAll('.anatomy-pin-badge').forEach(function (b) { b.remove(); });
    mount.classList.toggle('anatomy-active', state.anatomyOn);
    if (!state.anatomyOn) return;
    mount.querySelectorAll('[data-pin]').forEach(function (el) {
      var p = el.getAttribute('data-pin');
      if (!p) return;
      var badge = document.createElement('span');
      badge.className = 'anatomy-pin-badge';
      badge.textContent = p;
      el.appendChild(badge);
    });
  }

  function renderDetail(filtered) {
    var empty = document.getElementById('studioEmpty');
    var host = document.getElementById('featureDetail');
    if (!filtered.length) {
      empty.classList.remove('hidden');
      host.innerHTML = '';
      return;
    }
    empty.classList.add('hidden');
    var idx = filtered.findIndex(function (f) { return f.id === state.selectedId; });
    if (idx < 0) { idx = 0; state.selectedId = filtered[0].id; }
    var f = filtered[idx];
    var d = getDecision(f.id);
    var done = isCompleted(f);
    var V = window.SE_VIZ;
    var implOptions = IMPLS[f.id] || [];
    var chosenImpl = getChosenImpl(f);
    var activeFiles = chosenImpl && chosenImpl.files && chosenImpl.files.length ? chosenImpl.files : f.solution.filesToTouch;

    var completionBannerHtml = done
      ? '<div class="completion-banner" role="status">' +
          '<div class="completion-banner-ico">' + (V ? V.ico('check', 18, 'currentColor') : '&#10003;') + '</div>' +
          '<div class="completion-banner-body">' +
            '<div class="completion-banner-title">' +
              '<span>' + (f.status === 'fixed-recent' ? 'Completed &amp; Shipped in SharpExplorer' : 'Implementation Completed') + '</span>' +
              (chosenImpl ? '<span class="completion-banner-impl">' + esc(chosenImpl.title) + '</span>' : '') +
            '</div>' +
            '<div class="completion-banner-sub">' +
              (f.status === 'fixed-recent'
                ? 'Shipped in the workspace codebase and verified with passing unit tests.' +
                  (f.sharpExplorer.missing && f.sharpExplorer.missing.length ? ' Optional follow-ups remain deferred (' + f.sharpExplorer.missing.length + ').' : '')
                : 'This selected implementation is marked complete &mdash; checkmarks now replace its menu icons across the Q&amp;A board.') +
            '</div>' +
          '</div>' +
          '<div class="completion-banner-actions">' +
            (f.status === 'fixed-recent'
              ? '<span class="pill pill-fixed-recent">&#10003; Shipped in Codebase</span>'
              : '<button class="btn btn-xs" id="undoCompleteBannerBtn" type="button">Mark Incomplete</button>') +
          '</div>' +
        '</div>'
      : '';

    var implPickerHtml = implOptions.length
      ? '<div class="impl-picker-head" id="implPicker">' +
          '<span class="impl-picker-title">' + (V ? V.ico(done ? 'check' : 'sliders', 13, done ? 'var(--green)' : 'var(--accent)') : '') + ' Choose a Best-Practice Implementation (' + implOptions.length + ' options)</span>' +
          '<div class="demo-row-flex" style="gap:6px">' +
            (chosenImpl ? '<span class="impl-chosen-banner">&#10003; Selected: ' + esc(chosenImpl.title) + '</span>' + (d.implId ? '<button class="btn btn-xs" id="clearImplBtn" type="button">Clear</button>' : '') : '<span class="muted" style="font-size:11px">Click any card to select your preferred approach</span>') +
            (f.status === 'fixed-recent'
              ? '<span class="pill pill-fixed-recent">&#10003; Shipped</span>'
              : '<button class="btn btn-xs ' + (d.implemented ? 'btn-done-active' : 'btn-done-mark') + '" id="toggleImplDoneBtn" type="button">' + (d.implemented ? '&#10003; Implemented' : '&#10003; Mark Implemented') + '</button>') +
          '</div>' +
        '</div>' +
        '<div class="impl-grid">' + implOptions.map(function (opt) {
          var isSel = chosenImpl && chosenImpl.id === opt.id;
          var isCardDone = (isSel && done) || !!opt.implemented;
          return '<div class="impl-card' + (isSel ? ' selected' : '') + (isCardDone ? ' implemented' : '') + (opt.recommended ? ' recommended' : '') + '" data-impl-pick="' + esc(opt.id) + '" role="button" tabindex="0">' +
            '<div class="impl-card-top">' +
              '<span class="impl-radio">' + (isSel ? '&#10003;' : '') + '</span>' +
              '<span class="impl-card-title">' + esc(opt.title) + '</span>' +
            '</div>' +
            '<div class="impl-badges">' +
              (isCardDone ? '<span class="pill pill-fixed-recent">&#10003; Implemented</span>' : '') +
              (opt.recommended ? '<span class="pill pill-in-scope">Recommended</span>' : '') +
              (opt.badge && !(isCardDone && opt.badge === 'Implemented ✓') ? '<span class="pill pill-prio">' + esc(opt.badge) + '</span>' : '') +
            '</div>' +
            '<div class="impl-meta">' +
              '<span class="pill pill-neutral">Effort: ' + esc(opt.effort) + '</span>' +
              '<span class="pill pill-neutral">Risk: ' + esc(opt.risk) + '</span>' +
              '<span class="pill pill-neutral">AOT: ' + esc(opt.aot) + '</span>' +
            '</div>' +
            '<p class="impl-summary">' + esc(opt.summary) + '</p>' +
            '<div class="impl-lists">' +
              (opt.pros || []).map(function (p) { return '<div class="impl-pro"><b>+</b><span>' + esc(p) + '</span></div>'; }).join('') +
              (opt.cons || []).map(function (c) { return '<div class="impl-con"><b>&minus;</b><span>' + esc(c) + '</span></div>'; }).join('') +
            '</div>' +
            '<button class="impl-choose-btn" type="button" data-impl-btn="' + esc(opt.id) + '">' + (isSel && done ? '&#10003; Selected &amp; Implemented' : isSel ? '&#10003; Selected Implementation' : 'Choose This Implementation') + '</button>' +
          '</div>';
        }).join('') + '</div>'
      : '';

    var legendHtml = state.anatomyOn
      ? '<div class="anatomy-legend">' + f.visualElements.map(function (v) {
          return '<div class="anatomy-legend-item"><span class="pin-num">' + v.pin + '</span><div><strong>' + esc(v.name) + '</strong><div class="muted">' + esc(v.target) + ' — ' + esc(v.spec) + '</div></div></div>';
        }).join('') + '</div>'
      : '';

    host.innerHTML =
      completionBannerHtml +
      '<div class="feature-header">' +
        '<div class="fh-left">' +
          '<div class="fh-meta">' +
            '<span class="num-badge">#' + String(f.num).padStart(2, '0') + ' / ' + FEATURES.length + '</span>' +
            '<span class="pill pill-' + f.status + '">' + statusLabel(f.status) + '</span>' +
            '<span class="pill pill-' + f.scope + '">' + (f.scope === 'in-scope' ? 'In-Scope (PLAN.md)' : 'Extended Ecosystem') + '</span>' +
            '<span class="pill pill-prio">Baseline: ' + esc(f.priority) + '</span>' +
            '<span class="pill pill-neutral">Effort: ' + esc(f.effort) + '</span>' +
            '<span class="pill pill-neutral">' + esc(catName(f.category)) + '</span>' +
            (chosenImpl ? '<span class="impl-chosen-banner">&#10003; Impl: ' + esc(chosenImpl.title) + '</span>' : '') +
          '</div>' +
          '<h1 class="feature-title">' + esc(f.title) + '</h1>' +
          '<p class="feature-summary">' + esc(f.summary) + '</p>' +
        '</div>' +
        '<div class="fh-nav">' +
          '<button class="btn btn-xs" id="prevFeatBtn" type="button"' + (idx <= 0 ? ' disabled' : '') + '>&larr; Prev</button>' +
          '<button class="btn btn-xs" id="nextFeatBtn" type="button"' + (idx >= filtered.length - 1 ? ' disabled' : '') + '>Next &rarr;</button>' +
        '</div>' +
      '</div>' +

      '<div class="demo-card">' +
        '<div class="demo-toolbar">' +
          '<div class="demo-toolbar-left">' +
            '<span class="live-badge">Interactive Visual</span>' +
            '<span class="demo-hint">' + esc(f.demoHint) + '</span>' +
          '</div>' +
          '<div class="demo-toolbar-right">' +
            '<button class="btn btn-xs' + (state.anatomyOn ? ' active' : '') + '" id="anatomyBtn" type="button">&#128205; Anatomy Pins (' + f.visualElements.length + ')</button>' +
            '<button class="btn btn-xs" id="resetDemoBtn" type="button">&#8635; Reset Demo</button>' +
          '</div>' +
        '</div>' +
        renderConceptBar(f) +
        '<div class="demo-mount" id="demoMount"></div>' +
        legendHtml +
      '</div>' +

      '<div class="qa-grid">' +
        /* Q1 */
        '<article class="qa-card">' +
          '<div class="qa-head" data-qa-toggle><span class="qa-badge q1-badge">Q1</span><h2 class="qa-title">What does this feature do in rustyfiles?</h2></div>' +
          '<div class="qa-body">' +
            '<p>' + esc(f.rustyfiles.whatItDoes) + '</p>' +
            '<ul class="qa-list">' + f.rustyfiles.highlights.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('') + '</ul>' +
            '<div class="sub-label">rustyfiles Source References</div>' +
            '<div class="refs-row">' + f.rustyfiles.refs.map(function (r) { return '<button class="ref-chip" type="button" data-copy-ref="' + esc(r) + '">' + esc(r) + '</button>'; }).join('') + '</div>' +
          '</div>' +
        '</article>' +

        /* Q2 */
        '<article class="qa-card">' +
          '<div class="qa-head" data-qa-toggle><span class="qa-badge q2-badge">Q2</span><h2 class="qa-title">What does SharpExplorer have today &amp; what is still missing?</h2></div>' +
          '<div class="qa-body">' +
            '<div class="compare-cols">' +
              '<div class="compare-box today"><h4>Exists Today</h4><p style="margin:0">' + esc(f.sharpExplorer.today) + '</p></div>' +
              '<div class="compare-box missing"><h4>Still Missing / Unwired</h4><ul class="qa-list" style="margin:0">' + f.sharpExplorer.missing.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('') + '</ul></div>' +
            '</div>' +
            '<div class="sub-label">SharpExplorer Source References</div>' +
            '<div class="refs-row">' + f.sharpExplorer.refs.map(function (r) { return '<button class="ref-chip" type="button" data-copy-ref="' + esc(r) + '">' + esc(r) + '</button>'; }).join('') + '</div>' +
          '</div>' +
        '</article>' +

        /* Q3 */
        '<article class="qa-card">' +
          '<div class="qa-head" data-qa-toggle><span class="qa-badge q3-badge">Q3</span><h2 class="qa-title">Suggested SharpExplorer Implementations &amp; Visual Elements</h2></div>' +
          '<div class="qa-body">' +
            '<p>' + esc(f.solution.overview) + '</p>' +
            implPickerHtml +
            '<div class="sub-label">Visual Elements Anatomy (matches numbered Anatomy Pins above)</div>' +
            '<table class="ve-table"><thead><tr><th style="width:44px">Pin</th><th style="width:190px">Element</th><th style="width:180px">Target File</th><th>Visual &amp; Interaction Spec</th></tr></thead><tbody>' +
              f.visualElements.map(function (v) {
                return '<tr><td><span class="pin-num">' + v.pin + '</span></td><td><strong>' + esc(v.name) + '</strong></td><td><code>' + esc(v.target) + '</code></td><td>' + esc(v.spec) + '</td></tr>';
              }).join('') +
            '</tbody></table>' +
            '<div class="sub-label">' + (chosenImpl ? 'Files to Create / Touch (for chosen: ' + esc(chosenImpl.title) + ')' : 'Files to Create / Touch') + '</div>' +
            '<div class="refs-row">' + activeFiles.map(function (r) { return '<button class="ref-chip' + (chosenImpl ? ' impl-active-file' : '') + '" type="button" data-copy-ref="' + esc(r) + '">' + esc(r) + '</button>'; }).join('') + '</div>' +
            '<div class="sub-label">NativeAOT, GC &amp; Non-Blocking Guardrails</div>' +
            '<ul class="qa-list">' + f.solution.guardrails.map(function (g) { return '<li>' + esc(g) + '</li>'; }).join('') + '</ul>' +
            '<div class="demo-note"><strong>Verification:</strong> ' + esc(f.solution.verification) + '</div>' +
          '</div>' +
        '</article>' +

        /* Q4 */
        '<article class="qa-card">' +
          '<div class="qa-head" data-qa-toggle><span class="qa-badge q4-badge">Q4</span><h2 class="qa-title">Your Triage Decision &amp; Design Q&amp;A</h2></div>' +
          '<div class="qa-body">' +
            (implOptions.length ? '<div class="demo-row-flex" style="margin-bottom:12px;justify-content:space-between;background:var(--bg);border:1px solid var(--border);border-radius:8px;padding:8px 10px">' +
              '<div class="demo-row-flex" style="gap:6px"><strong style="font-size:11.5px">Chosen Implementation:</strong>' +
              (chosenImpl ? '<span class="impl-chosen-banner">&#10003; ' + esc(chosenImpl.title) + '</span>' : '<span class="muted" style="font-size:11.5px">Not selected yet</span>') + '</div>' +
              '<div class="demo-row-flex" style="gap:5px">' + implOptions.map(function (opt) {
                var sel = chosenImpl && chosenImpl.id === opt.id;
                return '<button class="opt-chip' + (sel ? ' selected' : '') + '" type="button" data-impl-quick="' + esc(opt.id) + '" style="padding:4px 8px;font-size:11px">' + (sel ? '&#10003; ' : '') + esc(opt.title) + '</button>';
              }).join('') +
              (f.status !== 'fixed-recent'
                ? '<button class="btn btn-xs ' + (d.implemented ? 'btn-done-active' : 'btn-done-mark') + '" id="q4ToggleDoneBtn" type="button">' + (d.implemented ? '&#10003; Implemented' : '&#10003; Mark Implemented') + '</button>'
                : '') +
              '</div></div>' : '') +
            '<div class="sub-label" style="margin-top:0">1. Priority Decision</div>' +
            '<div class="triage-row">' +
              [['P0', 'Build Next (P0)'], ['P1', 'Build Later (P1)'], ['P2', 'Defer (P2)'], ['Skip', 'Skip']].map(function (p) {
                var sel = d.priority === p[0] ? ' selected-' + p[0] : '';
                return '<button class="triage-btn' + sel + '" type="button" data-triage-pick="' + p[0] + '">' + p[1] + '</button>';
              }).join('') +
            '</div>' +
            '<div class="sub-label">2. Design Question</div>' +
            '<div class="design-q-prompt">' + esc(f.designQuestion.prompt) + '</div>' +
            '<div class="option-chips">' +
              f.designQuestion.options.map(function (opt) {
                return '<button class="opt-chip' + (d.designAnswer === opt ? ' selected' : '') + '" type="button" data-opt-pick="' + esc(opt) + '">' + esc(opt) + '</button>';
              }).join('') +
            '</div>' +
            '<div class="sub-label">3. Notes / Custom Direction</div>' +
            '<textarea class="notes-area" id="featureNote" placeholder="Capture any edge cases, shortcut preferences, or implementation notes…">' + esc(d.note || '') + '</textarea>' +
            '<div class="q4-footer">' +
              '<span class="save-hint" id="saveHint">Saved automatically to browser localStorage' + (CAN_SYNC ? ' + decisions.json.' : '.') + '</span>' +
              '<button class="btn btn-primary btn-xs" id="saveNextBtn" type="button">Next Unanswered &rarr;</button>' +
            '</div>' +
          '</div>' +
        '</article>' +
      '</div>';

    /* Mount interactive demo */
    var mount = document.getElementById('demoMount');
    var demoFn = DEMOS[f.id];
    if (typeof demoFn === 'function') {
      try {
        demoFn(mount, f, { toast: toast, refreshPins: applyAnatomyPins });
      } catch (err) {
        mount.innerHTML = '<div class="mock-row danger-row">Demo render error: ' + esc(err && err.message ? err.message : err) + '</div>';
      }
    } else {
      mount.innerHTML = '<div class="muted">Interactive prototype missing for <code>' + esc(f.id) + '</code>.</div>';
    }
    applyAnatomyPins();

    /* Wire detail events */
    document.getElementById('prevFeatBtn').addEventListener('click', function () {
      if (idx > 0) { state.selectedId = filtered[idx - 1].id; renderStudio(); }
    });
    document.getElementById('nextFeatBtn').addEventListener('click', function () {
      if (idx < filtered.length - 1) { state.selectedId = filtered[idx + 1].id; renderStudio(); }
    });
    document.getElementById('anatomyBtn').addEventListener('click', function () {
      state.anatomyOn = !state.anatomyOn;
      renderDetail(filtered);
    });
    document.getElementById('resetDemoBtn').addEventListener('click', function () {
      renderDetail(filtered);
      toast('Demo reset');
    });
    host.querySelectorAll('[data-qa-toggle]').forEach(function (hd) {
      hd.addEventListener('click', function () { hd.parentElement.classList.toggle('collapsed'); });
    });
    host.querySelectorAll('[data-copy-ref]').forEach(function (c) {
      c.addEventListener('click', function () {
        var text = c.dataset.copyRef;
        if (navigator.clipboard) navigator.clipboard.writeText(text).catch(function () {});
        toast('Copied: ' + text);
      });
    });
    host.querySelectorAll('[data-triage-pick]').forEach(function (b) {
      b.addEventListener('click', function () {
        var val = b.dataset.triagePick;
        d.priority = d.priority === val ? null : val;
        saveState(); updateKpis(); renderSidebar(getFiltered());
        host.querySelectorAll('[data-triage-pick]').forEach(function (x) {
          x.className = 'triage-btn' + (d.priority === x.dataset.triagePick ? ' selected-' + d.priority : '');
        });
      });
    });
    host.querySelectorAll('[data-opt-pick]').forEach(function (b) {
      b.addEventListener('click', function () {
        var val = b.dataset.optPick;
        d.designAnswer = d.designAnswer === val ? null : val;
        saveState(); updateKpis(); renderSidebar(getFiltered());
        host.querySelectorAll('[data-opt-pick]').forEach(function (x) {
          x.classList.toggle('selected', d.designAnswer === x.dataset.optPick);
        });
      });
    });
    function pickImpl(implId) {
      d.implId = d.implId === implId ? null : implId;
      saveState(); updateKpis(); renderSidebar(getFiltered());
      var picked = getChosenImpl(f);
      toast(picked ? 'Selected implementation: ' + picked.title : 'Cleared implementation choice');
      renderDetail(getFiltered());
    }
    host.querySelectorAll('[data-impl-pick]').forEach(function (card) {
      card.addEventListener('click', function (e) {
        if (e.target.closest('[data-impl-btn]')) return;
        pickImpl(card.dataset.implPick);
      });
      card.addEventListener('keydown', function (e) {
        if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); pickImpl(card.dataset.implPick); }
      });
    });
    host.querySelectorAll('[data-impl-btn]').forEach(function (b) {
      b.addEventListener('click', function (e) { e.stopPropagation(); pickImpl(b.dataset.implBtn); });
    });
    host.querySelectorAll('[data-impl-quick]').forEach(function (b) {
      b.addEventListener('click', function () { pickImpl(b.dataset.implQuick); });
    });
    function toggleImplemented() {
      d.implemented = !d.implemented;
      if (d.implemented && !d.implId && implOptions.length) {
        var rec = implOptions.find(function (x) { return x.recommended; }) || implOptions[0];
        d.implId = rec.id;
      }
      saveState(); updateKpis(); renderStudio();
      toast(d.implemented ? 'Marked as implemented ✓' : 'Marked as incomplete');
    }
    var toggleDoneBtn = document.getElementById('toggleImplDoneBtn');
    if (toggleDoneBtn) toggleDoneBtn.addEventListener('click', toggleImplemented);
    var q4ToggleDoneBtn = document.getElementById('q4ToggleDoneBtn');
    if (q4ToggleDoneBtn) q4ToggleDoneBtn.addEventListener('click', toggleImplemented);
    var undoBannerBtn = document.getElementById('undoCompleteBannerBtn');
    if (undoBannerBtn) undoBannerBtn.addEventListener('click', toggleImplemented);
    var clrImpl = document.getElementById('clearImplBtn');
    if (clrImpl) clrImpl.addEventListener('click', function () {
      d.implId = null;
      if (f.status !== 'fixed-recent') d.implemented = false;
      saveState(); updateKpis(); renderSidebar(getFiltered());
      toast('Cleared implementation choice'); renderDetail(getFiltered());
    });
    var noteEl = document.getElementById('featureNote');
    noteEl.addEventListener('input', function () {
      d.note = noteEl.value;
      saveState(); updateKpis();
      document.getElementById('saveHint').textContent = 'Saved ✓';
    });
    document.getElementById('saveNextBtn').addEventListener('click', function () {
      var list = getFiltered();
      var cur = list.findIndex(function (x) { return x.id === f.id; });
      for (var step = 1; step <= list.length; step++) {
        var cand = list[(cur + step) % list.length];
        if (!isAnswered(cand.id)) {
          state.selectedId = cand.id;
          renderStudio();
          return;
        }
      }
      toast('Every visible feature has been triaged!');
    });
  }

  function renderStudio() {
    var filtered = getFiltered();
    renderSidebar(filtered);
    renderDetail(filtered);
  }

  function renderMatrix() {
    var catSel = document.getElementById('matrixCategoryFilter');
    if (!catSel.options.length) {
      catSel.innerHTML = '<option value="all">Category: All (' + CATS.length + ')</option>' +
        CATS.map(function (c) { return '<option value="' + c.id + '">' + esc(c.name) + '</option>'; }).join('');
    }
    var q = state.search.trim().toLowerCase();
    var items = FEATURES.filter(function (f) {
      if (state.scope !== 'all' && f.scope !== state.scope) return false;
      if (state.matrixCat !== 'all' && f.category !== state.matrixCat) return false;
      if (state.matrixStatus === 'fixed-recent') {
        if (!isCompleted(f)) return false;
      } else if (state.matrixStatus !== 'all' && f.status !== state.matrixStatus) return false;
      if (state.hideCompleted && state.matrixStatus !== 'fixed-recent' && isCompleted(f)) return false;
      if (state.matrixPriority !== 'all' && f.priority !== state.matrixPriority) return false;
      if (q && (f.title + ' ' + f.summary + ' ' + catName(f.category)).toLowerCase().indexOf(q) < 0) return false;
      return true;
    });
    document.getElementById('matrixSubtitle').textContent = 'Showing ' + items.length + ' of ' + FEATURES.length + ' features. Click any card to inspect its live demo & Q&A.';
    document.getElementById('matrixGrid').innerHTML = items.map(function (f) {
      var d = state.decisions[f.id];
      var done = isCompleted(f);
      var decBadge = d && d.priority ? '<span class="pill pill-in-scope">Decision: ' + d.priority + '</span>' : '';
      var chosenImpl = getChosenImpl(f);
      var implBadge = chosenImpl ? '<span class="impl-chosen-banner" style="font-size:10px;padding:2px 7px">&#10003; ' + esc(chosenImpl.title) + '</span>' : '';
      var V = window.SE_VIZ;
      var icoTone = done ? ' completed' : (f.scope === 'extended' ? ' ext' : f.status === 'bug-unwired' ? ' bug' : '');
      var visualStrip = V
        ? '<div class="mc-visual"><div class="mc-visual-ico' + icoTone + '">' + V.ico(done ? 'check' : catIcon(f.category), 16, 'currentColor') + '</div>' +
            '<div class="mc-visual-chips">' + f.visualElements.slice(0, 3).map(function (v) { return '<span class="mc-chip" title="' + esc(v.name) + '">' + esc(v.name) + '</span>'; }).join('') + '</div></div>'
        : '';
      return '<article class="matrix-card' + (done ? ' is-completed' : '') + '" data-open-feat="' + f.id + '">' +
        '<div class="mc-top"><span class="num-badge">#' + String(f.num).padStart(2, '0') + '</span><div class="demo-row-flex" style="gap:4px"><span class="pill pill-' + f.status + '">' + statusLabel(f.status) + '</span>' + (done && f.status !== 'fixed-recent' ? '<span class="pill pill-fixed-recent">&#10003; Implemented</span>' : '') + (f.scope === 'extended' ? '<span class="pill pill-extended">EXT</span>' : '') + '</div></div>' +
        visualStrip +
        '<h3>' + esc(f.title) + '</h3>' +
        '<p>' + esc(f.summary) + '</p>' +
        '<div class="mc-foot"><span class="muted" style="font-size:11px">' + esc(catName(f.category)) + ' · ' + f.priority + ' · ' + f.effort + '</span>' + decBadge + implBadge + '<span class="mc-cta">Open Demo &rarr;</span></div>' +
      '</article>';
    }).join('');
    document.querySelectorAll('[data-open-feat]').forEach(function (card) {
      card.addEventListener('click', function () {
        state.selectedId = card.dataset.openFeat;
        setViewMode('studio');
      });
    });
  }

  function setViewMode(mode) {
    state.viewMode = mode;
    document.getElementById('studioView').classList.toggle('hidden', mode !== 'studio');
    document.getElementById('matrixView').classList.toggle('hidden', mode !== 'matrix');
    document.querySelectorAll('#viewModeGroup .seg-btn').forEach(function (b) {
      b.classList.toggle('active', b.dataset.view === mode);
    });
    if (mode === 'studio') renderStudio(); else renderMatrix();
  }

  function buildExportText() {
    var list = state.exportAnsweredOnly ? FEATURES.filter(function (f) { return isAnswered(f.id); }) : FEATURES;
    if (state.exportFmt === 'json') {
      return JSON.stringify({
        exportedAt: new Date().toISOString(),
        totalFeatures: FEATURES.length,
        includedCount: list.length,
        items: list.map(function (f) {
          var d = state.decisions[f.id] || {};
          var ci = getChosenImpl(f);
          return {
            num: f.num, id: f.id, title: f.title, category: f.category,
            scope: f.scope, status: f.status, baselinePriority: f.priority, effort: f.effort,
            userPriority: d.priority || null,
            implemented: isCompleted(f),
            chosenImplementation: ci ? { id: ci.id, title: ci.title, effort: ci.effort, risk: ci.risk, summary: ci.summary, files: ci.files } : null,
            designAnswer: d.designAnswer || null,
            note: d.note || '',
            filesToTouch: ci && ci.files && ci.files.length ? ci.files : f.solution.filesToTouch
          };
        })
      }, null, 2);
    }
    var groups = [
      ['P0', 'Build Next (P0)'],
      ['P1', 'Build Later (P1)'],
      ['P2', 'Defer (P2)'],
      ['Skip', 'Skipped / Out of Scope'],
      [null, 'Unanswered']
    ];
    var md = ['# SharpExplorer vs rustyfiles — Feature-Gap Roadmap', '', 'Exported: ' + new Date().toISOString(), 'Total features: ' + list.length, ''];
    groups.forEach(function (g) {
      var bucket = list.filter(function (f) {
        var p = state.decisions[f.id] && state.decisions[f.id].priority ? state.decisions[f.id].priority : null;
        return p === g[0];
      });
      if (!bucket.length) return;
      md.push('## ' + g[1] + ' (' + bucket.length + ')', '');
      bucket.forEach(function (f) {
        var d = state.decisions[f.id] || {};
        var ci = getChosenImpl(f);
        var expFiles = ci && ci.files && ci.files.length ? ci.files : f.solution.filesToTouch;
        md.push('### #' + f.num + ' ' + f.title + ' (`' + statusLabel(f.status) + '`, Effort `' + f.effort + '`' + (isCompleted(f) ? ' · Implemented ✓' : '') + ')');
        md.push('- **Category:** ' + catName(f.category) + ' | **Scope:** ' + f.scope);
        if (ci) md.push('- **Chosen Implementation:** ' + ci.title + ' (Effort `' + ci.effort + '`, Risk `' + ci.risk + '`) — ' + ci.summary);
        if (d.designAnswer) md.push('- **Design choice:** ' + d.designAnswer);
        if (d.note && d.note.trim()) md.push('- **Notes:** ' + d.note.trim());
        md.push('- **Files:** ' + expFiles.map(function (x) { return '`' + x + '`'; }).join(', '));
        md.push('');
      });
    });
    return md.join('\n');
  }

  function openExport() {
    document.getElementById('exportPreview').textContent = buildExportText();
    document.getElementById('exportModal').classList.remove('hidden');
  }

  function resetFilters(includeShowCompleted) {
    state.scope = 'all'; state.status = 'all'; state.priority = 'all'; state.triage = 'all'; state.search = '';
    if (includeShowCompleted) state.hideCompleted = false;
    document.getElementById('globalSearch').value = '';
    document.getElementById('clearSearchBtn').classList.add('hidden');
    document.getElementById('statusFilter').value = 'all';
    document.getElementById('priorityFilter').value = 'all';
    document.getElementById('triageFilter').value = 'all';
    syncHideCompletedUi();
    if (includeShowCompleted) saveState();
    document.querySelectorAll('#scopePills .seg-btn').forEach(function (b) { b.classList.toggle('active', b.dataset.scope === 'all'); });
    document.querySelectorAll('#kpiStrip .kpi-card').forEach(function (b) { b.classList.toggle('active', b.dataset.kpi === 'all'); });
    if (state.viewMode === 'studio') renderStudio(); else renderMatrix();
  }

  function wireGlobalEvents() {
    document.getElementById('themeToggle').addEventListener('click', function () {
      state.theme = state.theme === 'dark' ? 'light' : 'dark';
      applyTheme(); saveState();
    });

    document.querySelectorAll('#scopePills .seg-btn').forEach(function (b) {
      b.addEventListener('click', function () {
        state.scope = b.dataset.scope;
        document.querySelectorAll('#scopePills .seg-btn').forEach(function (x) { x.classList.toggle('active', x === b); });
        if (state.viewMode === 'studio') renderStudio(); else renderMatrix();
      });
    });

    document.querySelectorAll('#viewModeGroup .seg-btn').forEach(function (b) {
      b.addEventListener('click', function () { setViewMode(b.dataset.view); });
    });

    document.querySelectorAll('#kpiStrip .kpi-card').forEach(function (card) {
      card.addEventListener('click', function () {
        var k = card.dataset.kpi;
        document.querySelectorAll('#kpiStrip .kpi-card').forEach(function (x) { x.classList.toggle('active', x === card); });
        state.scope = 'all'; state.status = 'all'; state.priority = 'all'; state.triage = 'all';
        if (k === 'in-scope-missing') { state.scope = 'in-scope'; state.status = 'missing'; }
        else if (k === 'partial-unwired') { state.status = 'partial-unwired'; }
        else if (k === 'fixed-recent') { state.status = 'fixed-recent'; state.hideCompleted = false; saveState(); syncHideCompletedUi(); }
        else if (k === 'extended') { state.scope = 'extended'; }
        document.getElementById('statusFilter').value = state.status === 'partial-unwired' ? 'all' : state.status;
        document.querySelectorAll('#scopePills .seg-btn').forEach(function (x) { x.classList.toggle('active', x.dataset.scope === state.scope); });
        if (state.viewMode === 'studio') renderStudio(); else renderMatrix();
      });
    });

    var sInp = document.getElementById('globalSearch');
    var clr = document.getElementById('clearSearchBtn');
    sInp.addEventListener('input', function () {
      state.search = sInp.value;
      clr.classList.toggle('hidden', !state.search);
      if (state.viewMode === 'studio') renderStudio(); else renderMatrix();
    });
    clr.addEventListener('click', function () {
      state.search = ''; sInp.value = ''; clr.classList.add('hidden');
      if (state.viewMode === 'studio') renderStudio(); else renderMatrix();
    });

    ['statusFilter', 'priorityFilter', 'triageFilter'].forEach(function (id) {
      var key = id.replace('Filter', '');
      document.getElementById(id).addEventListener('change', function (e) {
        state[key] = e.target.value;
        if ((id === 'statusFilter' && state.status === 'fixed-recent') || (id === 'triageFilter' && state.triage === 'implemented')) {
          state.hideCompleted = false;
          saveState();
          syncHideCompletedUi();
        }
        renderStudio();
      });
    });

    function onHideCompletedChange(e) {
      state.hideCompleted = !!e.target.checked;
      saveState();
      syncHideCompletedUi();
      if (state.viewMode === 'studio') renderStudio(); else renderMatrix();
    }
    var hcb = document.getElementById('hideCompletedToggle');
    if (hcb) hcb.addEventListener('change', onHideCompletedChange);
    var mhcb = document.getElementById('matrixHideCompletedToggle');
    if (mhcb) mhcb.addEventListener('change', onHideCompletedChange);

    document.getElementById('resetFiltersBtn').addEventListener('click', function () { resetFilters(false); });
    document.getElementById('emptyResetBtn').addEventListener('click', function () { resetFilters(true); });

    document.getElementById('matrixCategoryFilter').addEventListener('change', function (e) { state.matrixCat = e.target.value; renderMatrix(); });
    document.getElementById('matrixStatusFilter').addEventListener('change', function (e) {
      state.matrixStatus = e.target.value;
      if (state.matrixStatus === 'fixed-recent') {
        state.hideCompleted = false;
        saveState();
        syncHideCompletedUi();
      }
      renderMatrix();
    });
    document.getElementById('matrixPriorityFilter').addEventListener('change', function (e) { state.matrixPriority = e.target.value; renderMatrix(); });

    document.getElementById('exportBtn').addEventListener('click', openExport);
    document.getElementById('progressBadge').addEventListener('click', openExport);
    document.getElementById('closeExportBtn').addEventListener('click', function () { document.getElementById('exportModal').classList.add('hidden'); });
    document.getElementById('exportModal').addEventListener('click', function (e) { if (e.target.id === 'exportModal') document.getElementById('exportModal').classList.add('hidden'); });
    document.querySelectorAll('#exportFormatTabs .seg-btn').forEach(function (b) {
      b.addEventListener('click', function () {
        state.exportFmt = b.dataset.fmt;
        document.querySelectorAll('#exportFormatTabs .seg-btn').forEach(function (x) { x.classList.toggle('active', x === b); });
        document.getElementById('exportPreview').textContent = buildExportText();
      });
    });
    document.getElementById('exportAnsweredOnly').addEventListener('change', function (e) {
      state.exportAnsweredOnly = e.target.checked;
      document.getElementById('exportPreview').textContent = buildExportText();
    });
    document.getElementById('copyExportBtn').addEventListener('click', function () {
      var txt = document.getElementById('exportPreview').textContent;
      if (navigator.clipboard) navigator.clipboard.writeText(txt).catch(function () {});
      toast('Copied ' + state.exportFmt.toUpperCase() + ' to clipboard');
    });
    document.getElementById('downloadExportBtn').addEventListener('click', function () {
      var txt = document.getElementById('exportPreview').textContent;
      var ext = state.exportFmt === 'json' ? 'json' : 'md';
      var blob = new Blob([txt], { type: 'text/plain;charset=utf-8' });
      var url = URL.createObjectURL(blob);
      var a = document.createElement('a');
      a.href = url; a.download = 'sharpexplorer-feature-gap-roadmap.' + ext; a.click();
      setTimeout(function () { URL.revokeObjectURL(url); }, 1000);
      toast('Downloaded roadmap.' + ext);
    });
    document.getElementById('resetAllDecisionsBtn').addEventListener('click', function () {
      if (!confirm('Clear all saved priority decisions, design answers, and notes?')) return;
      state.decisions = {}; saveState(); updateKpis();
      document.getElementById('exportPreview').textContent = buildExportText();
      renderStudio(); toast('Cleared all saved answers');
    });

    /* Keyboard navigation */
    document.addEventListener('keydown', function (e) {
      if (e.key === 'Escape') { document.getElementById('exportModal').classList.add('hidden'); return; }
      var tag = (e.target && e.target.tagName) ? e.target.tagName.toLowerCase() : '';
      if (tag === 'input' || tag === 'textarea' || tag === 'select') return;
      if (e.key === '/') { e.preventDefault(); sInp.focus(); }
      else if (e.key.toLowerCase() === 't') { state.theme = state.theme === 'dark' ? 'light' : 'dark'; applyTheme(); saveState(); }
      else if (e.key.toLowerCase() === 'a' && state.viewMode === 'studio') { state.anatomyOn = !state.anatomyOn; renderDetail(getFiltered()); }
      else if (e.key.toLowerCase() === 'j' && state.viewMode === 'studio') {
        var lf = getFiltered(), i = lf.findIndex(function (x) { return x.id === state.selectedId; });
        if (i >= 0 && i < lf.length - 1) { state.selectedId = lf[i + 1].id; renderStudio(); }
      } else if (e.key.toLowerCase() === 'k' && state.viewMode === 'studio') {
        var lb = getFiltered(), j = lb.findIndex(function (x) { return x.id === state.selectedId; });
        if (j > 0) { state.selectedId = lb[j - 1].id; renderStudio(); }
      }
    });
  }

  loadState();
  applyTheme();
  syncHideCompletedUi();
  updateKpis();
  wireGlobalEvents();
  renderStudio();
  syncOnLoad();
})();
