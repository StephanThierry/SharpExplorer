/* SharpExplorer Feature-Gap Interactive Visual Demos — Part 1 (SE_VIZ Kit + Features 1–27) */
window.SE_DEMOS = window.SE_DEMOS || {};

(function () {
  function esc(s) {
    return String(s == null ? '' : s)
      .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
  }

  /* Crisp inline Lucide-style SVG icon kit (zero external CDNs, 100% file:// safe) */
  var ICONS = {
    folder: '<path d="M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2Z"/>',
    file: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8Z"/><path d="M14 2v6h6"/>',
    code: '<polyline points="16 18 22 12 16 6"/><polyline points="8 6 2 12 8 18"/>',
    image: '<rect x="3" y="3" width="18" height="18" rx="2"/><circle cx="8.5" cy="8.5" r="1.5"/><path d="m21 15-5-5L5 21"/>',
    video: '<rect x="2" y="5" width="15" height="14" rx="2"/><path d="m17 10 5-3v10l-5-3Z"/>',
    audio: '<path d="M9 18V5l12-2v13"/><circle cx="6" cy="18" r="3"/><circle cx="18" cy="16" r="3"/>',
    archive: '<rect x="2" y="4" width="20" height="5" rx="1"/><path d="M4 9v9a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V9"/><path d="M10 13h4"/>',
    link: '<path d="M10 13a5 5 0 0 0 7.54.54l3-3a5 5 0 0 0-7.07-7.07l-1.72 1.71"/><path d="M14 11a5 5 0 0 0-7.54-.54l-3 3a5 5 0 0 0 7.07 7.07l1.71-1.71"/>',
    trash: '<path d="M3 6h18"/><path d="M8 6V4h8v2"/><path d="M19 6l-1 14a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2L5 6"/>',
    shield: '<path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10Z"/><path d="m9 12 2 2 4-4"/>',
    search: '<circle cx="11" cy="11" r="7"/><path d="m20 20-3.5-3.5"/>',
    terminal: '<polyline points="4 17 10 11 4 5"/><line x1="12" y1="19" x2="20" y2="19"/>',
    git: '<circle cx="6" cy="6" r="2.5"/><circle cx="6" cy="18" r="2.5"/><circle cx="18" cy="12" r="2.5"/><path d="M6 8.5v7M8.5 18H13a5 5 0 0 0 5-5v-1"/>',
    cloud: '<path d="M17.5 19H7a4 4 0 0 1-.5-7.97A6 6 0 0 1 18 9.5a3.5 3.5 0 0 1-.5 9.5Z"/>',
    tag: '<path d="M20.59 13.41 11 3H4v7l9.59 9.59a2 2 0 0 0 2.82 0l4.18-4.18a2 2 0 0 0 0-2.82Z"/><circle cx="7.5" cy="7.5" r="1.2"/>',
    lock: '<rect x="4" y="11" width="16" height="10" rx="2"/><path d="M8 11V7a4 4 0 0 1 8 0v4"/>',
    mouseLeft: '<rect x="6" y="3" width="12" height="18" rx="6"/><path d="M12 3v7"/><path d="M6 10h6V3" fill="currentColor" fill-opacity="0.35"/>',
    mouseRight: '<rect x="6" y="3" width="12" height="18" rx="6"/><path d="M12 3v7"/><path d="M12 3v7h6" fill="currentColor" fill-opacity="0.35"/>',
    split: '<rect x="3" y="4" width="18" height="16" rx="2"/><line x1="12" y1="4" x2="12" y2="20"/>',
    tabs: '<rect x="3" y="5" width="18" height="14" rx="2"/><path d="M3 10h18"/><path d="M9 5v5M15 5v5"/>',
    sliders: '<line x1="4" y1="21" x2="4" y2="14"/><line x1="4" y1="10" x2="4" y2="3"/><line x1="12" y1="21" x2="12" y2="12"/><line x1="12" y1="8" x2="12" y2="3"/><line x1="20" y1="21" x2="20" y2="16"/><line x1="20" y1="12" x2="20" y2="3"/><line x1="1" y1="14" x2="7" y2="14"/><line x1="9" y1="8" x2="15" y2="8"/><line x1="17" y1="16" x2="23" y2="16"/>',
    zap: '<polygon points="13 2 3 14 12 14 11 22 21 10 12 10 13 2"/>',
    check: '<polyline points="20 6 9 17 4 12"/>',
    alert: '<path d="M10.29 3.86 1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0Z"/><line x1="12" y1="9" x2="12" y2="13"/><line x1="12" y1="17" x2="12.01" y2="17"/>',
    arrowRight: '<line x1="5" y1="12" x2="19" y2="12"/><polyline points="12 5 19 12 12 19"/>',
    drive: '<line x1="22" y1="12" x2="2" y2="12"/><path d="M5.45 5.11 2 12v6a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-6l-3.45-6.89A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11Z"/><circle cx="7" cy="16" r="1"/><circle cx="11" cy="16" r="1"/>',
    globe: '<circle cx="12" cy="12" r="9"/><path d="M3.6 9h16.8M3.6 15h16.8M12 3a13 13 0 0 1 0 18M12 3a13 13 0 0 0 0 18"/>',
    usb: '<circle cx="12" cy="20" r="2"/><path d="M12 18V4"/><path d="m9 7 3-3 3 3"/><path d="M12 14h4v-3"/><circle cx="16" cy="10" r="1.2"/>',
    copy: '<rect x="9" y="9" width="12" height="12" rx="2"/><path d="M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1"/>',
    scissors: '<circle cx="6" cy="6" r="3"/><circle cx="6" cy="18" r="3"/><line x1="20" y1="4" x2="8.12" y2="15.88"/><line x1="14.47" y1="14.48" x2="20" y2="20"/><line x1="8.12" y1="8.12" x2="12" y2="12"/>',
    bookmark: '<path d="M19 21l-7-5-7 5V5a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2Z"/>',
    home: '<path d="m3 10 9-7 9 7v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2Z"/><path d="M9 22V12h6v10"/>'
  };

  function ico(name, size, color) {
    var sz = size || 16;
    var body = ICONS[name] || ICONS.file;
    var col = color || 'currentColor';
    return '<span class="viz-svg-ico" style="color:' + col + '">' +
      '<svg viewBox="0 0 24 24" width="' + sz + '" height="' + sz + '" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">' + body + '</svg></span>';
  }

  function winChrome(title, pathStr, toolbarHtml, bodyHtml, statusLeft, statusRight) {
    return '<div class="viz-shell">' +
      '<div class="viz-titlebar">' +
        '<span class="viz-win-dots"><i></i><i></i><i></i></span>' +
        '<span class="viz-win-title">' + esc(title) + '</span>' +
        '<span class="viz-path-pill">' + ico('folder', 11, 'var(--folder)') + '<span>' + esc(pathStr) + '</span></span>' +
      '</div>' +
      (toolbarHtml ? '<div class="mock-toolbar">' + toolbarHtml + '</div>' : '') +
      bodyHtml +
      ((statusLeft || statusRight) ? '<div class="mock-statusbar"><span>' + (statusLeft || '') + '</span><span>' + (statusRight || '') + '</span></div>' : '') +
    '</div>';
  }

  function flow(steps) {
    return '<div class="viz-flow">' + steps.map(function (s, i) {
      return (i > 0 ? '<span class="viz-flow-arrow">' + ico('arrowRight', 13, 'var(--muted)') + '</span>' : '') +
        '<div class="viz-flow-step">' +
          '<div class="viz-flow-ico ' + (s.tone || '') + '">' + ico(s.icon || 'zap', 14, 'currentColor') + '</div>' +
          '<div class="viz-flow-text"><div class="viz-flow-title">' + esc(s.title) + '</div>' +
          (s.sub ? '<div class="viz-flow-sub">' + esc(s.sub) + '</div>' : '') + '</div>' +
        '</div>';
    }).join('') + '</div>';
  }

  function compare(beforeTitle, beforeHtml, afterTitle, afterHtml) {
    return '<div class="viz-compare">' +
      '<div class="viz-compare-col before"><div class="viz-compare-head">' + ico('alert', 13, 'var(--red)') + '<span>' + esc(beforeTitle) + '</span></div>' + beforeHtml + '</div>' +
      '<div class="viz-compare-col after"><div class="viz-compare-head">' + ico('check', 13, 'var(--green)') + '<span>' + esc(afterTitle) + '</span></div>' + afterHtml + '</div>' +
    '</div>';
  }

  function fileRow(iconName, color, name, sub, rightHtml, rowClass, extraAttrs) {
    return '<div class="viz-file-row ' + (rowClass || '') + '"' + (extraAttrs || '') + '>' +
      '<span class="viz-file-icon" style="color:' + (color || 'var(--accent)') + '">' + ico(iconName, 14, color || 'var(--accent)') + '</span>' +
      '<div class="viz-file-meta"><div class="viz-file-name">' + esc(name) + '</div>' + (sub ? '<div class="viz-file-sub">' + esc(sub) + '</div>' : '') + '</div>' +
      (rightHtml || '') +
    '</div>';
  }

  function mouseDragSvg(btn, label) {
    var isRight = btn === 'right';
    var leftFill = isRight ? 'none' : 'rgba(96,165,250,0.65)';
    var rightFill = isRight ? 'rgba(251,191,36,0.75)' : 'none';
    var accent = isRight ? '#fbbf24' : '#60a5fa';
    return '<div class="viz-mouse-badge">' +
      '<svg viewBox="0 0 96 58" width="94" height="56" aria-hidden="true">' +
        '<rect x="6" y="7" width="32" height="44" rx="15" fill="rgba(255,255,255,0.03)" stroke="var(--border-strong)" stroke-width="2"/>' +
        '<path d="M22 7 L22 25 L6 25 A15 15 0 0 1 22 7 Z" fill="' + leftFill + '" stroke="var(--border-strong)" stroke-width="1.2"/>' +
        '<path d="M22 7 A15 15 0 0 1 38 25 L22 25 Z" fill="' + rightFill + '" stroke="var(--border-strong)" stroke-width="1.2"/>' +
        '<rect x="20" y="13" width="4" height="8" rx="2" fill="var(--text)" opacity="0.65"/>' +
        '<path d="M44 29 C58 29, 64 18, 86 24" fill="none" stroke="' + accent + '" stroke-width="2.4" stroke-dasharray="4 3" stroke-linecap="round"/>' +
        '<polyline points="80 18 88 24 80 30" fill="none" stroke="' + accent + '" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"/>' +
      '</svg>' +
      '<strong style="color:' + accent + '">' + esc(label || (isRight ? 'Right Drag' : 'Left Drag')) + '</strong>' +
    '</div>';
  }

  window.SE_VIZ = {
    ico: ico,
    winChrome: winChrome,
    flow: flow,
    compare: compare,
    fileRow: fileRow,
    mouseDragSvg: mouseDragSvg
  };

  var D = window.SE_DEMOS;

  /* 1. tab-power-features */
  D['tab-power-features'] = function (el, f, h) {
    var state = {
      vertical: false,
      termOpen: false,
      active: 1,
      editing: null,
      nextId: 5,
      tabs: [
        { id: 1, title: 'Projects', path: 'D:\\dev\\SharpExplorer', pinned: true },
        { id: 2, title: 'Downloads', path: 'C:\\Users\\MSI\\Downloads', pinned: false },
        { id: 3, title: 'rustyfiles', path: 'D:\\dev\\rustyfiles', pinned: false },
        { id: 4, title: 'Screenshots', path: 'C:\\Users\\MSI\\Pictures', pinned: false }
      ],
      closed: [{ id: 99, title: 'ReleaseNotes', path: 'D:\\releases\\v1.0', pinned: false }]
    };
    function render() {
      var pinned = state.tabs.filter(function (t) { return t.pinned; });
      var normal = state.tabs.filter(function (t) { return !t.pinned; });
      var ordered = pinned.concat(normal);
      var activeTab = state.tabs.find(function (t) { return t.id === state.active; }) || ordered[0] || { id: 0, title: 'Empty', path: 'C:\\' };
      var tabHtml = ordered.map(function (t) {
        var pinAttr = t.pinned && t.id === pinned[0].id ? ' data-pin="1"' : (!t.pinned && t.id === normal[0].id ? ' data-pin="2"' : '');
        var cls = 'mock-tab' + (t.id === state.active ? ' active' : '') + (t.pinned ? ' pinned' : '');
        var label = t.pinned ? ico('bookmark', 12, 'var(--accent)') : (state.editing === t.id
          ? '<input class="mock-input tab-edit-inp" value="' + esc(t.title) + '" style="width:92px;height:21px;" />'
          : ico('folder', 12, 'var(--folder)') + '<span>' + esc(t.title) + '</span>');
        return '<div class="' + cls + '" data-tab="' + t.id + '"' + pinAttr + ' title="' + esc(t.path) + ' (double-click to rename)">' +
          label +
          '<button class="tab-pin-btn" data-pin-toggle="' + t.id + '" title="' + (t.pinned ? 'Unpin' : 'Pin tab') + '" style="border:0;background:0;color:inherit;cursor:pointer;font-size:10px;padding:0 2px;opacity:.7">' + (t.pinned ? '&#8226;' : '&#8982;') + '</button>' +
          (!t.pinned && state.tabs.length > 1 ? '<span class="tab-close" data-close="' + t.id + '">&times;</span>' : '') +
          '</div>';
      }).join('');

      var termMenu = state.termOpen ? '<div class="mock-menu" style="position:absolute;right:10px;top:38px;z-index:20">' +
        ['PowerShell 7 (pwsh.exe)', 'Windows Cmd (cmd.exe)', 'Ubuntu WSL 2', 'Git Bash'].map(function (p) {
          return '<button class="mock-menu-item" data-launch-term="' + esc(p) + '"><span>' + ico('terminal', 12, 'var(--accent)') + ' ' + esc(p) + '</span></button>';
        }).join('') + '</div>' : '';

      var body = state.vertical
        ? '<div class="mock-body" style="position:relative">' +
            '<div class="mock-sidebar" data-pin="4" style="width:205px;gap:3px">' + tabHtml +
              '<button class="mock-btn" data-new-tab style="margin-top:6px">+ New Tab (Ctrl+T)</button>' +
            '</div>' +
            '<div class="mock-main"><div class="demo-row-flex" style="margin-bottom:8px">' + ico('folder', 15, 'var(--folder)') + '<strong>' + esc(activeTab.title) + '</strong><span class="mock-pill accent">' + esc(activeTab.path) + '</span></div>' +
            fileRow('code', 'var(--accent)', 'MainWindow.axaml.cs', 'TabState & shortcut wiring', '<span class="mock-pill green">Wired</span>') +
            '<div class="demo-note">Vertical tab rail keeps 15+ long folder names readable at a glance.</div></div>' +
          '</div>'
        : '<div class="mock-main" style="min-height:92px"><div class="demo-row-flex" style="margin-bottom:8px">' + ico('folder', 15, 'var(--folder)') + '<strong>Active: ' + esc(activeTab.title) + '</strong><span class="mock-pill accent">' + esc(activeTab.path) + '</span></div>' +
            fileRow('tabs', 'var(--accent)', 'Power Tab Controls', 'Double-click label to rename · toggle pin (⌖) · close with ×', '<span class="mock-pill">Drag reorder</span>') + '</div>';

      el.innerHTML =
        '<div class="viz-shell" style="position:relative">' +
          '<div class="viz-titlebar">' +
            '<span class="viz-win-dots"><i></i><i></i><i></i></span>' +
            (state.vertical ? '<span class="mock-pill" data-pin="1">Vertical Mode</span>' : tabHtml + '<button class="mock-btn" data-new-tab style="padding:2px 7px">+</button>') +
            '<div class="demo-spacer"></div>' +
            '<button class="mock-btn" data-reopen ' + (state.closed.length ? '' : 'disabled') + '>Reopen (' + state.closed.length + ')</button>' +
            '<button class="mock-btn" data-pin="3" data-term-btn>' + ico('terminal', 12, 'var(--accent)') + ' Terminal &#9662;</button>' +
            '<button class="mock-btn' + (state.vertical ? ' active' : '') + '" ' + (state.vertical ? '' : 'data-pin="4"') + ' data-toggle-vert>' + (state.vertical ? 'Horizontal' : 'Vertical Tabs') + '</button>' +
          '</div>' + termMenu + body +
          '<div class="mock-statusbar"><span>Now wired: <span class="viz-kbd">Ctrl+T</span> <span class="viz-kbd">Ctrl+W</span> <span class="viz-kbd">Ctrl+Tab</span> <span class="viz-kbd">Alt+&larr;/&rarr;/&uarr;</span></span><span>Closed stack: ' + state.closed.length + ' tab(s)</span></div>' +
        '</div>';

      el.querySelectorAll('[data-tab]').forEach(function (n) {
        n.addEventListener('click', function (e) {
          if (e.target.closest('[data-pin-toggle],[data-close],.tab-edit-inp')) return;
          state.active = +n.dataset.tab; render();
        });
        n.addEventListener('dblclick', function () {
          var t = state.tabs.find(function (x) { return x.id === +n.dataset.tab; });
          if (t && !t.pinned) { state.editing = t.id; render(); var inp = el.querySelector('.tab-edit-inp'); if (inp) { inp.focus(); inp.select(); } }
        });
      });
      var editInp = el.querySelector('.tab-edit-inp');
      if (editInp) {
        var commit = function () {
          var t = state.tabs.find(function (x) { return x.id === state.editing; });
          if (t && editInp.value.trim()) t.title = editInp.value.trim();
          state.editing = null; render();
        };
        editInp.addEventListener('blur', commit);
        editInp.addEventListener('keydown', function (e) { if (e.key === 'Enter') commit(); if (e.key === 'Escape') { state.editing = null; render(); } });
      }
      el.querySelectorAll('[data-pin-toggle]').forEach(function (b) {
        b.addEventListener('click', function (e) { e.stopPropagation(); var t = state.tabs.find(function (x) { return x.id === +b.dataset.pinToggle; }); if (t) t.pinned = !t.pinned; render(); });
      });
      el.querySelectorAll('[data-close]').forEach(function (b) {
        b.addEventListener('click', function (e) {
          e.stopPropagation(); var id = +b.dataset.close; var idx = state.tabs.findIndex(function (x) { return x.id === id; });
          if (idx >= 0) { state.closed.unshift(state.tabs.splice(idx, 1)[0]); if (state.active === id && state.tabs.length) state.active = state.tabs[0].id; render(); }
        });
      });
      var nt = el.querySelector('[data-new-tab]');
      if (nt) nt.addEventListener('click', function () { var id = state.nextId++; state.tabs.push({ id: id, title: 'Folder ' + id, path: 'D:\\work\\folder-' + id, pinned: false }); state.active = id; render(); });
      el.querySelector('[data-reopen]').addEventListener('click', function () { var r = state.closed.shift(); if (r) { state.tabs.push(r); state.active = r.id; h.toast('Reopened "' + r.title + '" (Ctrl+Shift+T)'); render(); } });
      el.querySelector('[data-toggle-vert]').addEventListener('click', function () { state.vertical = !state.vertical; render(); });
      el.querySelector('[data-term-btn]').addEventListener('click', function () { state.termOpen = !state.termOpen; render(); });
      el.querySelectorAll('[data-launch-term]').forEach(function (b) { b.addEventListener('click', function () { state.termOpen = false; h.toast('Launched ' + b.dataset.launchTerm + ' in ' + activeTab.path); render(); }); });
      h.refreshPins();
    }
    render();
  };

  /* 2. saved-sessions */
  D['saved-sessions'] = function (el, f, h) {
    var sessions = [
      { id: 'dev', name: 'Dev Build', dual: true, tabs: ['SharpExplorer', 'rustyfiles', 'tests\\Benchmarks'], right: 'bin\\Release\\win-x64' },
      { id: 'photo', name: 'Photo Sort', dual: false, tabs: ['DCIM\\2026', 'Lightroom Exports', 'Wallpapers'], right: null },
      { id: 'ops', name: 'Release Ops', dual: true, tabs: ['Packaging', 'Dist\\Artifacts'], right: '\\\\nas\\releases' }
    ];
    var active = 'dev';
    function render() {
      var cur = sessions.find(function (s) { return s.id === active; }) || sessions[0];
      var tb = '<span data-pin="1" class="demo-row-flex" style="gap:5px">' + sessions.map(function (s) {
        return '<button class="mock-btn' + (s.id === active ? ' active' : '') + '" data-sess="' + s.id + '">' + ico(s.dual ? 'split' : 'tabs', 12, 'currentColor') + ' ' + esc(s.name) + ' <span class="mock-badge">' + s.tabs.length + '</span></button>';
      }).join('') + '</span><div class="demo-spacer"></div><button class="mock-btn primary" data-pin="2" data-save>+ Save Current Session</button>';
      var body = '<div class="mock-main" data-pin="3">' +
        '<div class="demo-row-flex" style="margin-bottom:8px">' + cur.tabs.map(function (t) { return '<span class="mock-pill accent">' + ico('folder', 11, 'var(--folder)') + ' ' + esc(t) + '</span>'; }).join('') + '</div>' +
        (cur.dual
          ? '<div class="demo-grid-2"><div class="mock-dialog" style="padding:10px;box-shadow:none">' + fileRow('folder', 'var(--folder)', 'Left Pane', cur.tabs[0], '<span class="mock-pill">Active</span>') + '</div><div class="mock-dialog" style="padding:10px;box-shadow:none;border-color:var(--accent)">' + fileRow('split', 'var(--accent)', 'Right Dual Pane', cur.right, '<span class="mock-pill accent">Split</span>') + '</div></div>'
          : '<div class="mock-dialog" style="padding:10px;box-shadow:none">' + fileRow('tabs', 'var(--accent)', 'Single Pane Workspace', 'Restores ' + cur.tabs.length + ' tabs, pinned marks & sort orders', '<span class="mock-pill green">Auto-restore</span>') + '</div>') +
      '</div>';
      el.innerHTML = winChrome('SharpExplorer — Sessions', 'sessions.json', tb, body, 'Persisted atomically in %AppData%', cur.dual ? 'Dual-pane snapshot' : 'Single-pane snapshot');
      el.querySelectorAll('[data-sess]').forEach(function (b) { b.addEventListener('click', function () { active = b.dataset.sess; render(); }); });
      el.querySelector('[data-save]').addEventListener('click', function () { var n = sessions.length + 1; sessions.push({ id: 'ws-' + n, name: 'Workspace ' + n, dual: n % 2 === 0, tabs: ['Active Tab', 'Docs'], right: n % 2 === 0 ? 'Archive' : null }); active = 'ws-' + n; h.toast('Saved "Workspace ' + n + '" to sessions.json'); render(); });
      h.refreshPins();
    }
    render();
  };

  /* 3. command-palette-quick-jump */
  D['command-palette-quick-jump'] = function (el, f, h) {
    var mode = 'commands', q = '';
    var data = {
      commands: [
        { ico: 'split', name: 'Toggle Dual Pane', sub: 'View', key: 'F3' },
        { ico: 'code', name: 'Bulk Rename Selected', sub: 'File Operations', key: 'Ctrl+Shift+R' },
        { ico: 'zap', name: 'Compare Panes', sub: 'Dual Pane', key: 'Shift+F2' },
        { ico: 'trash', name: 'Open Recycle Bin', sub: 'Navigation', key: '' },
        { ico: 'image', name: 'Toggle Preview Pane', sub: 'View', key: 'Alt+P' }
      ],
      folders: [
        { ico: 'folder', name: 'SharpExplorer', sub: 'D:\\dev\\github.com\\SharpExplorer', key: '42 visits' },
        { ico: 'folder', name: 'rustyfiles', sub: 'D:\\dev\\github.com\\rustyfiles', key: '19 visits' },
        { ico: 'folder', name: 'Downloads', sub: 'C:\\Users\\MSI\\Downloads', key: '88 visits' }
      ],
      tabs: [
        { ico: 'bookmark', name: 'Projects (Pinned)', sub: 'Window 1 · Tab 1', key: 'Active' },
        { ico: 'tabs', name: 'Screenshots', sub: 'Window 1 · Tab 3', key: 'Open' },
        { ico: 'tabs', name: 'ReleaseNotes', sub: 'Recently closed', key: 'Reopen' }
      ],
      jump: [
        { ico: 'globe', name: 'Explorer: C:\\Program Files\\dotnet', sub: 'Open File Explorer Window', key: 'Win' },
        { ico: 'bookmark', name: 'Bookmark: Docs Portal', sub: 'https://learn.microsoft.com', key: 'URL' },
        { ico: 'search', name: 'Index: SharpExplorer.slnx', sub: 'D:\\dev\\github.com\\SharpExplorer', key: '0.4 ms' }
      ]
    };
    function render() {
      var list = data[mode].filter(function (i) { return !q || (i.name + ' ' + i.sub).toLowerCase().indexOf(q.toLowerCase()) >= 0; });
      el.innerHTML =
        '<div class="mock-dialog" style="max-width:580px;margin:0 auto;border-color:var(--accent)">' +
          '<div class="demo-row-flex" data-pin="1" style="margin-bottom:8px">' +
            [['commands', 'Commands', 'Ctrl+Shift+P'], ['folders', 'Folders', 'Ctrl+P'], ['tabs', 'Tabs', 'Ctrl+Shift+A'], ['jump', 'Quick Jump', 'Ctrl+G']].map(function (m) {
              return '<button class="mock-btn' + (mode === m[0] ? ' active' : '') + '" data-mode="' + m[0] + '">' + m[1] + ' <span class="mock-badge">' + m[2] + '</span></button>';
            }).join('') +
          '</div>' +
          '<div style="position:relative;margin-bottom:8px"><span style="position:absolute;left:10px;top:9px">' + ico('search', 14, 'var(--accent)') + '</span>' +
          '<input class="mock-input" data-pin="2" data-q value="' + esc(q) + '" placeholder="Type to fuzzy-filter ' + mode + '…" style="width:100%;height:34px;padding-left:32px;font-size:12.5px" /></div>' +
          '<div class="mock-list" data-pin="3">' +
            (list.length ? list.map(function (item) {
              return '<button class="viz-file-row" data-run="' + esc(item.name) + '" style="width:100%;cursor:pointer;text-align:left;border:1px solid transparent">' +
                '<span class="viz-file-icon" style="color:var(--accent)">' + ico(item.ico, 14, 'var(--accent)') + '</span>' +
                '<div class="viz-file-meta"><div class="viz-file-name">' + esc(item.name) + '</div><div class="viz-file-sub">' + esc(item.sub) + '</div></div>' +
                (item.key ? '<span class="viz-kbd">' + esc(item.key) + '</span>' : '') +
              '</button>';
            }).join('') : '<div class="muted" style="padding:10px">No matches for "' + esc(q) + '"</div>') +
          '</div>' +
        '</div>';
      el.querySelectorAll('[data-mode]').forEach(function (b) { b.addEventListener('click', function () { mode = b.dataset.mode; render(); }); });
      var inp = el.querySelector('[data-q]');
      inp.addEventListener('input', function () { q = inp.value; render(); var i2 = el.querySelector('[data-q]'); i2.focus(); i2.setSelectionRange(q.length, q.length); });
      el.querySelectorAll('[data-run]').forEach(function (r) { r.addEventListener('click', function () { h.toast('Executed: ' + r.dataset.run); }); });
      h.refreshPins();
    }
    render();
  };

  /* 4. bookmarks-bar */
  D['bookmarks-bar'] = function (el, f, h) {
    var open = null;
    var items = [
      { type: 'folder', name: 'Work', children: ['D:\\Work\\Specs', 'D:\\Work\\Invoices'] },
      { type: 'folder', name: 'Repos', children: ['D:\\dev\\SharpExplorer', 'D:\\dev\\rustyfiles'] },
      { type: 'link', name: 'Downloads', target: 'C:\\Users\\MSI\\Downloads' },
      { type: 'url', name: 'Avalonia Docs', target: 'https://docs.avaloniaui.net' }
    ];
    function render() {
      var tb = items.map(function (it, idx) {
        if (it.type === 'folder') {
          return '<button class="mock-btn' + (open === idx ? ' active' : '') + '" ' + (idx === 0 ? 'data-pin="1"' : '') + ' data-open="' + idx + '">' + ico('folder', 12, 'var(--folder)') + ' ' + esc(it.name) + ' &#9662;</button>';
        }
        return '<button class="mock-btn" data-go="' + esc(it.target) + '">' + ico(it.type === 'url' ? 'globe' : 'drive', 12, it.type === 'url' ? 'var(--accent)' : 'var(--muted)') + ' ' + esc(it.name) + '</button>';
      }).join('') +
      '<div class="demo-spacer"></div>' +
      '<button class="mock-btn primary" data-pin="2" data-add>+ Bookmark</button>' +
      '<button class="mock-btn" data-pin="3" data-overflow>&raquo;</button>';
      var body = '<div class="mock-main" style="position:relative;overflow:visible;min-height:110px">' +
        (open !== null ? '<div class="mock-menu" style="margin-bottom:8px;max-width:260px">' +
          items[open].children.map(function (c) { return '<button class="mock-menu-item" data-go="' + esc(c) + '"><span>' + ico('folder', 12, 'var(--folder)') + ' ' + esc(c) + '</span></button>'; }).join('') +
        '</div>' : '') +
        compare('Before (Sidebar Only)', fileRow('bookmark', 'var(--muted)', 'Flat PinnedFolders', 'No nested menus, no web URLs, no HTML import'),
          'With Bookmarks Bar (Ctrl+Shift+B)', fileRow('folder', 'var(--folder)', 'Nested Folders + URLs + Overflow', 'Netscape HTML import/export (Chrome/Edge/Firefox)', '<span class="mock-pill green">28px slim</span>')) +
      '</div>';
      el.innerHTML = winChrome('SharpExplorer — Bookmarks Bar', 'D:\\dev\\SharpExplorer', tb, body, 'Hidden by default · toggle Ctrl+Shift+B', items.length + ' items');
      el.querySelectorAll('[data-open]').forEach(function (b) { b.addEventListener('click', function () { var i = +b.dataset.open; open = open === i ? null : i; render(); }); });
      el.querySelectorAll('[data-go]').forEach(function (b) { b.addEventListener('click', function () { open = null; h.toast('Navigate: ' + b.dataset.go); render(); }); });
      el.querySelector('[data-add]').addEventListener('click', function () { items.push({ type: 'link', name: 'New #' + (items.length + 1), target: 'D:\\Pinned\\' + items.length }); h.toast('Added bookmark'); render(); });
      el.querySelector('[data-overflow]').addEventListener('click', function () { h.toast('Overflow menu holds bookmarks past viewport width'); });
      h.refreshPins();
    }
    render();
  };

  /* 5. spring-loaded-nav-anim */
  D['spring-loaded-nav-anim'] = function (el, f, h) {
    var path = ['Home', 'Projects'], anim = 'auto', progress = 0, timer = null;
    function render(slideCls) {
      var arcDash = Math.round((progress / 100) * 100.5);
      var tb = '<button class="mock-btn" data-back ' + (path.length <= 1 ? 'disabled' : '') + '>&larr; Back</button>' +
        '<span class="mock-pill accent">' + ico('folder', 11, 'var(--folder)') + ' ' + path.map(esc).join(' &rsaquo; ') + '</span>' +
        '<div class="demo-spacer"></div>' +
        '<button class="mock-btn' + (anim === 'auto' ? ' active' : '') + '" data-pin="3" data-anim>Anim: ' + (anim === 'auto' ? 'Auto Slide' : 'Off') + '</button>';
      var body = '<div class="mock-main ' + (slideCls || '') + '">' +
        '<div class="viz-drag-stage">' +
          '<div class="viz-file-row" style="border-color:var(--accent)">' + ico('file', 16, 'var(--accent)') + '<div class="viz-file-meta"><div class="viz-file-name">report.pdf</div><div class="viz-file-sub">Dragging over folder…</div></div></div>' +
          '<div class="viz-mouse-badge" data-pin="1"><svg viewBox="0 0 44 44" width="40" height="40"><circle cx="22" cy="22" r="16" fill="none" stroke="var(--surface3)" stroke-width="4"/><circle cx="22" cy="22" r="16" fill="none" stroke="var(--accent)" stroke-width="4" stroke-dasharray="' + arcDash + ' 101" transform="rotate(-90 22 22)"/><text x="22" y="26" text-anchor="middle" fill="var(--text)" font-size="9" font-weight="700">' + Math.round(progress) + '%</text></svg><span>700ms dwell ring</span></div>' +
          '<div class="viz-drop-zone ' + (timer ? 'active' : '') + '" data-pin="2">' +
            '<div class="demo-row-flex">' + ico('folder', 16, 'var(--folder)') + '<strong>' + esc(path[path.length - 1]) + '</strong></div>' +
            '<button class="mock-btn primary" data-dwell>' + (timer ? 'Opening…' : '&#9654; Simulate Drag Dwell') + '</button>' +
          '</div>' +
        '</div>' +
        '<div class="viz-callout-strip accent">' + ico('zap', 13, 'var(--accent)') + '<span>Cubic-bezier(0.1, 0.9, 0.2, 1.0) directional slide: <strong>R&rarr;L</strong> on drill-in, <strong>L&rarr;R</strong> on Back/Up (respects OS reduced-motion).</span></div>' +
      '</div>';
      el.innerHTML = winChrome('Spring-Loaded Folder', path.join('\\'), tb, body, 'Cycle guard blocks self-descendant', anim === 'auto' ? '200ms slide ON' : 'Animation OFF');
      el.querySelector('[data-back]').addEventListener('click', function () { if (path.length > 1) { path.pop(); render(anim === 'auto' ? 'anim-lr' : ''); } });
      el.querySelector('[data-anim]').addEventListener('click', function () { anim = anim === 'auto' ? 'off' : 'auto'; render(''); });
      el.querySelector('[data-dwell]').addEventListener('click', function () {
        if (timer) return; progress = 0; var start = Date.now();
        timer = setInterval(function () {
          progress = Math.min(100, ((Date.now() - start) / 700) * 100);
          var c = el.querySelectorAll('circle')[1], tx = el.querySelector('svg text');
          if (c) c.setAttribute('stroke-dasharray', Math.round(progress * 1.005) + ' 101');
          if (tx) tx.textContent = Math.round(progress) + '%';
          if (progress >= 100) { clearInterval(timer); timer = null; progress = 0; path.push('Subfolder ' + path.length); render(anim === 'auto' ? 'anim-rl' : ''); }
        }, 35);
      });
      h.refreshPins();
    }
    render('');
  };

  /* 6. home-page-hub */
  D['home-page-hub'] = function (el, f, h) {
    var tableMode = false, age = 'any', showSetup = true;
    var recents = [
      { id: 1, ico: 'file', n: 'Architecture.pdf', age: '24h', size: '4.2 MB' },
      { id: 2, ico: 'image', n: 'demo-capture.png', age: '24h', size: '1.1 MB' },
      { id: 3, ico: 'archive', n: 'backup-2026.7z', age: '7d', size: '420 MB' },
      { id: 4, ico: 'code', n: 'Roadmap.md', age: '30d', size: '18 KB' }
    ];
    function render() {
      var list = recents.filter(function (r) { return age === 'any' || (age === '24h' ? r.age === '24h' : r.age !== '30d'); });
      var drivesHtml = tableMode
        ? '<table class="ve-table" style="margin:0"><tr><th>Drive</th><th>Kind</th><th>Free</th><th>Total</th></tr><tr><td>' + ico('drive', 12, 'var(--accent)') + ' C:\\ OS</td><td>NVMe SSD</td><td>184 GB</td><td>1 TB</td></tr><tr><td>' + ico('drive', 12, 'var(--green)') + ' D:\\ Dev</td><td>NVMe SSD</td><td>612 GB</td><td>2 TB</td></tr><tr><td>' + ico('usb', 12, 'var(--amber)') + ' E:\\ USB</td><td>External</td><td>41 GB</td><td>128 GB</td></tr></table>'
        : '<div class="demo-grid-3">' +
            [['C:\\ OS', 'NVMe SSD', '184 GB free', 82, 'var(--accent)', 'drive'], ['D:\\ Dev', 'NVMe SSD', '612 GB free', 69, 'var(--green)', 'drive'], ['E:\\ USB', 'External', '41 GB free', 68, 'var(--amber)', 'usb']].map(function (d) {
              return '<div class="mock-dialog" style="padding:8px;box-shadow:none"><div class="demo-row-flex" style="gap:5px">' + ico(d[5], 13, d[4]) + '<strong>' + d[0] + '</strong></div><div class="mock-progress" style="margin:5px 0"><span style="width:' + d[3] + '%;background:' + d[4] + '"></span></div><span class="muted" style="font-size:10.5px">' + d[2] + ' · ' + d[1] + '</span></div>';
            }).join('') + '</div>';
      var tb = ico('home', 13, 'var(--accent)') + '<strong>Home Hub</strong><div class="demo-spacer"></div>' +
        '<button class="mock-btn' + (tableMode ? ' active' : '') + '" data-pin="1" data-tbl>' + (tableMode ? 'Card View' : 'Table View') + '</button>' +
        '<button class="mock-btn" data-pin="3" data-setup>' + (showSetup ? 'Hide Setup' : 'Show Setup') + '</button>';
      var body = '<div class="mock-main">' +
        (showSetup ? '<div class="viz-callout-strip green" style="margin-top:0;margin-bottom:8px">' + ico('check', 13, 'var(--green)') + '<strong>Quick Setup:</strong> <span class="mock-pill green">Dark Theme</span> <span class="mock-pill accent">Recycle Default</span> <span class="mock-pill">Pin Favorites</span></div>' : '') +
        drivesHtml +
        '<div class="demo-row-flex" data-pin="2" style="margin:10px 0 6px"><span class="sub-label" style="margin:0">Recent Files</span>' +
          [['any', 'Any'], ['24h', '24h'], ['7d', '7d']].map(function (a) { return '<button class="mock-btn' + (age === a[0] ? ' active' : '') + '" data-age="' + a[0] + '">' + a[1] + '</button>'; }).join('') +
        '</div>' +
        '<div class="mock-list">' + list.map(function (r) {
          return fileRow(r.ico, r.ico === 'image' ? 'var(--purple)' : 'var(--accent)', r.n, r.size, '<span class="mock-pill">' + r.age + '</span><button class="mock-btn" data-hide="' + r.id + '" style="padding:1px 6px">&times;</button>');
        }).join('') + '</div>' +
      '</div>';
      el.innerHTML = winChrome('SharpExplorer', 'sharp://home', tb, body, 'Offline recent links skipped silently', '<30ms target open');
      el.querySelector('[data-tbl]').addEventListener('click', function () { tableMode = !tableMode; render(); });
      el.querySelector('[data-setup]').addEventListener('click', function () { showSetup = !showSetup; render(); });
      el.querySelectorAll('[data-age]').forEach(function (b) { b.addEventListener('click', function () { age = b.dataset.age; render(); }); });
      el.querySelectorAll('[data-hide]').forEach(function (b) { b.addEventListener('click', function () { recents = recents.filter(function (x) { return x.id !== +b.dataset.hide; }); h.toast('Dismissed from Home feed (file untouched)'); render(); }); });
      h.refreshPins();
    }
    render();
  };

  /* 7. collapsible-grouping */
  D['collapsible-grouping'] = function (el, f, h) {
    var mode = 'modified', collapsed = {};
    var files = [
      { ico: 'file', n: 'BuildReport.pdf', t: 'Document', m: 'Today', s: 'Medium (1–10 MB)', tag: 'Urgent' },
      { ico: 'image', n: 'Screenshot.png', t: 'Image', m: 'Today', s: 'Small (<1 MB)', tag: 'Review' },
      { ico: 'archive', n: 'Archive2026.zip', t: 'Archive', m: 'This Week', s: 'Large (>100 MB)', tag: 'Done' },
      { ico: 'code', n: 'notes.md', t: 'Document', m: 'This Week', s: 'Small (<1 MB)', tag: 'Urgent' },
      { ico: 'image', n: 'hero.svg', t: 'Image', m: 'Older', s: 'Small (<1 MB)', tag: 'Review' }
    ];
    function keyOf(it) { return mode === 'type' ? it.t : mode === 'modified' ? it.m : mode === 'size' ? it.s : mode === 'tag' ? it.tag : ''; }
    function render() {
      var body = '';
      if (mode === 'none') {
        body = '<div class="mock-list">' + files.map(function (x) { return fileRow(x.ico, 'var(--accent)', x.n, x.t + ' · ' + x.m); }).join('') + '</div>';
      } else {
        var groups = {};
        files.forEach(function (x) { var k = keyOf(x); (groups[k] = groups[k] || []).push(x); });
        var first = true;
        body = Object.keys(groups).map(function (k) {
          var isCol = !!collapsed[k], pin = first ? ' data-pin="2"' : ''; first = false;
          var rows = isCol ? '' : '<div class="mock-list" style="padding:3px 0 3px 16px">' + groups[k].map(function (x) {
            return fileRow(x.ico, x.ico === 'image' ? 'var(--purple)' : x.ico === 'archive' ? 'var(--amber)' : 'var(--accent)', x.n, x.t, '<span class="muted">' + x.m + '</span>');
          }).join('') + '</div>';
          return '<div class="mock-row" data-fold="' + esc(k) + '"' + pin + ' style="background:var(--surface2);font-weight:700;cursor:pointer;margin-top:4px">' +
            '<span>' + (isCol ? '&#9656;' : '&#9662;') + ' ' + esc(k) + '</span><span class="mock-badge" data-pin="3">' + groups[k].length + '</span></div>' + rows;
        }).join('');
      }
      var tb = '<span data-pin="1" class="demo-row-flex" style="gap:4px"><span class="muted">Group:</span>' +
        ['modified', 'type', 'size', 'tag', 'none'].map(function (m) { return '<button class="mock-btn' + (mode === m ? ' active' : '') + '" data-gm="' + m + '">' + m[0].toUpperCase() + m.slice(1) + '</button>'; }).join('') +
        '</span><div class="demo-spacer"></div><button class="mock-btn" data-toggle-all>Collapse/Expand All</button>';
      el.innerHTML = winChrome('SharpExplorer — Grouped Details', 'D:\\Work\\Release', tb, '<div class="mock-main">' + body + '</div>', 'ComputeGroups bucketing fixed ✓', 'Pending: FileCanvas header render');
      el.querySelectorAll('[data-gm]').forEach(function (b) { b.addEventListener('click', function () { mode = b.dataset.gm; collapsed = {}; render(); }); });
      el.querySelectorAll('[data-fold]').forEach(function (b) { b.addEventListener('click', function () { var k = b.dataset.fold; collapsed[k] = !collapsed[k]; render(); }); });
      el.querySelector('[data-toggle-all]').addEventListener('click', function () { var anyOpen = files.some(function (x) { return !collapsed[keyOf(x)]; }); collapsed = {}; if (anyOpen) files.forEach(function (x) { collapsed[keyOf(x)] = true; }); render(); });
      h.refreshPins();
    }
    render();
  };

  /* 8. columns-cards-photos-views */
  D['columns-cards-photos-views'] = function (el, f, h) {
    var view = 'columns', colPath = ['src'];
    var tree = { root: ['src', 'docs', 'tests'], src: ['App', 'Core', 'Archives'], App: ['FileCanvas.cs', 'MainWindow.axaml'], Core: ['FolderCatalog.cs', 'NameKeys.cs'], Archives: ['ArchiveBrowser.cs'], docs: ['icon-packs.html'], tests: ['Core.Tests'] };
    function render() {
      var body = '';
      if (view === 'columns') {
        var cols = [tree.root];
        colPath.forEach(function (seg) { if (tree[seg]) cols.push(tree[seg]); });
        body = '<div data-pin="2" style="display:flex;gap:8px;overflow-x:auto">' + cols.map(function (items, ci) {
          return '<div class="mock-dialog" style="min-width:168px;padding:6px;box-shadow:none">' + items.map(function (name) {
            var isSel = colPath[ci] === name, isDir = !!tree[name];
            return '<div class="mock-row' + (isSel ? ' selected' : '') + '" data-col="' + ci + '" data-name="' + esc(name) + '" style="cursor:pointer">' +
              ico(isDir ? 'folder' : 'code', 13, isDir ? 'var(--folder)' : 'var(--accent)') + '<span style="flex:1">' + esc(name) + '</span>' + (isDir ? '&rsaquo;' : '') + '</div>';
          }).join('') + '</div>';
        }).join('') + '</div>';
      } else if (view === 'cards') {
        body = '<div class="demo-grid-2">' + [['image', 'var(--purple)', 'architecture.png', '1.4 MB · Image'], ['code', 'var(--accent)', 'release-notes.md', '12 KB · Markdown'], ['file', 'var(--green)', 'benchmark.csv', '84 KB · Table'], ['video', 'var(--amber)', 'video-demo.mp4', '48 MB · Video']].map(function (c) {
          return fileRow(c[0], c[1], c[2], c[3]);
        }).join('') + '</div>';
      } else if (view === 'photos') {
        body = '<div data-pin="3"><div class="sub-label" style="margin-top:0">December 2026 — Justified Aspect-Ratio Rows</div>' +
          '<div style="display:flex;gap:6px;margin-bottom:6px">' +
            '<div class="viz-thumb-art" style="flex:1.7;height:68px;background:linear-gradient(135deg,#2563eb,#06b6d4)">' + ico('image', 20, '#fff') + '<span style="position:absolute;bottom:5px;left:7px;font-size:10px">16:9 Panorama</span></div>' +
            '<div class="viz-thumb-art" style="flex:0.75;height:68px;background:linear-gradient(135deg,#7c3aed,#ec4899)">' + ico('image', 18, '#fff') + '<span style="position:absolute;bottom:5px;left:7px;font-size:10px">Portrait</span></div>' +
            '<div class="viz-thumb-art" style="flex:1.33;height:68px;background:linear-gradient(135deg,#059669,#10b981)">' + ico('image', 20, '#fff') + '<span style="position:absolute;bottom:5px;left:7px;font-size:10px">4:3 Photo</span></div>' +
          '</div>' +
          '<div style="display:flex;gap:6px">' +
            '<div class="viz-thumb-art" style="flex:1;height:56px;background:linear-gradient(135deg,#d97706,#f59e0b)"><span style="position:absolute;bottom:5px;left:7px;font-size:10px">1:1 Square</span></div>' +
            '<div class="viz-thumb-art" style="flex:2.1;height:56px;background:linear-gradient(135deg,#475569,#94a3b8)"><span style="position:absolute;bottom:5px;left:7px;font-size:10px">21:9 Ultrawide</span></div>' +
          '</div></div>';
      } else {
        body = '<div class="demo-grid-3"><div class="mock-dialog" style="padding:9px;box-shadow:none">' + ico('image', 16, 'var(--purple)') + ' <strong>Pictures\\</strong><div class="mock-pill green" style="margin-top:5px">Adaptive &rarr; Photos</div></div><div class="mock-dialog" style="padding:9px;box-shadow:none">' + ico('folder', 16, 'var(--folder)') + ' <strong>Downloads\\</strong><div class="mock-pill accent" style="margin-top:5px">Adaptive &rarr; Grouped</div></div><div class="mock-dialog" style="padding:9px;box-shadow:none">' + ico('code', 16, 'var(--accent)') + ' <strong>src\\Core\\</strong><div class="mock-pill" style="margin-top:5px">Adaptive &rarr; Details</div></div></div>';
      }
      var tb = '<span data-pin="1" class="demo-row-flex" style="gap:4px">' +
        [['columns', 'Columns (Ctrl+3)'], ['cards', 'Cards (Ctrl+4)'], ['photos', 'Photos (Ctrl+6)'], ['adaptive', 'Adaptive']].map(function (v) {
          return '<button class="mock-btn' + (view === v[0] ? ' active' : '') + '"' + (v[0] === 'photos' ? ' data-pin="3"' : '') + ' data-vw="' + v[0] + '">' + v[1] + '</button>';
        }).join('') + '</span>';
      el.innerHTML = winChrome('SharpExplorer — View Modes', 'D:\\dev\\SharpExplorer', tb, '<div class="mock-main">' + body + '</div>', 'DefaultView restored on startup ✓', 'View: ' + view);
      el.querySelectorAll('[data-vw]').forEach(function (b) { b.addEventListener('click', function () { view = b.dataset.vw; render(); }); });
      el.querySelectorAll('[data-col]').forEach(function (r) { r.addEventListener('click', function () { var ci = +r.dataset.col; colPath = colPath.slice(0, ci); colPath[ci] = r.dataset.name; render(); }); });
      h.refreshPins();
    }
    render();
  };

  /* 9. marquee-select-cut-marks */
  D['marquee-select-cut-marks'] = function (el, f, h) {
    var items = [
      { n: 'report.pdf', i: 'file', c: 'var(--red)' }, { n: 'logo.svg', i: 'image', c: 'var(--purple)' },
      { n: 'build.ps1', i: 'terminal', c: 'var(--accent)' }, { n: 'data.json', i: 'code', c: 'var(--amber)' },
      { n: 'photo.jpg', i: 'image', c: 'var(--green)' }, { n: 'notes.md', i: 'file', c: 'var(--muted)' },
      { n: 'app.exe', i: 'zap', c: 'var(--accent)' }, { n: 'index.html', i: 'globe', c: 'var(--amber)' }
    ];
    var selected = { 1: true }, cut = {}, cursor = 1;
    el.innerHTML = winChrome('SharpExplorer — Marquee & Cut Marks', 'D:\\Assets',
      '<button class="mock-btn" data-pin="2" data-cut>' + ico('scissors', 12, 'currentColor') + ' Ctrl+X Cut</button>' +
      '<button class="mock-btn" data-esc>Esc Clear Cut</button>' +
      '<button class="mock-btn" data-pin="3" data-left>&larr;</button><button class="mock-btn" data-right>&rarr;</button>' +
      '<div class="demo-spacer"></div><span class="mock-pill" data-sel-count>1 selected</span>',
      '<div class="mock-main" data-arena style="position:relative;user-select:none;min-height:150px">' +
        '<div class="demo-grid-3" style="grid-template-columns:repeat(4,minmax(0,1fr))" data-tiles></div>' +
        '<div class="marquee-box hidden" data-pin="1" data-box></div>' +
      '</div>',
      'Grid/List arrow keys fixed ✓', 'Drag empty space to draw marquee');
    var arena = el.querySelector('[data-arena]'), tilesEl = el.querySelector('[data-tiles]'), box = el.querySelector('[data-box]');
    function drawTiles() {
      var cnt = Object.keys(selected).filter(function (k) { return selected[k]; }).length;
      el.querySelector('[data-sel-count]').textContent = cnt + ' selected';
      tilesEl.innerHTML = items.map(function (it, i) {
        return '<div class="mock-row' + (selected[i] ? ' selected' : '') + (cut[i] ? ' cut' : '') + '" data-tile="' + i + '" ' + (i === 0 ? 'data-pin="2"' : '') + ' style="justify-content:center;flex-direction:column;gap:4px;padding:10px 6px;border:1px solid ' + (i === cursor ? 'var(--accent)' : 'var(--border)') + ';cursor:pointer">' +
          ico(it.i, 18, it.c) + '<strong style="font-size:11px">' + esc(it.n) + '</strong><span class="muted" style="font-size:9.5px">' + (cut[i] ? 'Cut (45%)' : (selected[i] ? 'Selected' : 'Idle')) + '</span></div>';
      }).join('');
      h.refreshPins();
    }
    var drag = null;
    arena.addEventListener('pointerdown', function (e) {
      if (e.target.closest('[data-tile]')) { var idx = +e.target.closest('[data-tile]').dataset.tile; if (!e.ctrlKey) selected = {}; selected[idx] = true; cursor = idx; drawTiles(); return; }
      var r = arena.getBoundingClientRect(); drag = { x0: e.clientX - r.left, y0: e.clientY - r.top };
      box.classList.remove('hidden'); box.style.left = drag.x0 + 'px'; box.style.top = drag.y0 + 'px'; box.style.width = '0px'; box.style.height = '0px';
      arena.setPointerCapture(e.pointerId);
    });
    arena.addEventListener('pointermove', function (e) {
      if (!drag) return; var r = arena.getBoundingClientRect(), x = e.clientX - r.left, y = e.clientY - r.top;
      var lx = Math.min(drag.x0, x), ly = Math.min(drag.y0, y), w = Math.abs(x - drag.x0), hh = Math.abs(y - drag.y0);
      box.style.left = lx + 'px'; box.style.top = ly + 'px'; box.style.width = w + 'px'; box.style.height = hh + 'px';
      selected = {};
      tilesEl.querySelectorAll('[data-tile]').forEach(function (t) { var tr = t.getBoundingClientRect(), tx = tr.left - r.left, ty = tr.top - r.top; if (lx < tx + tr.width && lx + w > tx && ly < ty + tr.height && ly + hh > ty) selected[+t.dataset.tile] = true; });
      drawTiles();
    });
    arena.addEventListener('pointerup', function () { drag = null; box.classList.add('hidden'); });
    el.querySelector('[data-cut]').addEventListener('click', function () { cut = Object.assign({}, selected); h.toast('Dimmed cut items (synced to clipboard sequence)'); drawTiles(); });
    el.querySelector('[data-esc]').addEventListener('click', function () { cut = {}; drawTiles(); });
    el.querySelector('[data-left]').addEventListener('click', function () { cursor = (cursor + items.length - 1) % items.length; selected = {}; selected[cursor] = true; drawTiles(); });
    el.querySelector('[data-right]').addEventListener('click', function () { cursor = (cursor + 1) % items.length; selected = {}; selected[cursor] = true; drawTiles(); });
    drawTiles();
  };

  /* 10. custom-property-columns */
  D['custom-property-columns'] = function (el, f, h) {
    var cols = { dim: true, dur: false, cam: false, auth: false };
    var rows = [
      { i: 'image', n: 'sunset.jpg', sz: '4.1 MB', dim: '3840×2160', dur: '—', cam: 'Sony A7 IV', auth: 'Alex' },
      { i: 'video', n: 'clip_01.mp4', sz: '112 MB', dim: '1920×1080', dur: '02:14', cam: 'FX3', auth: '—' },
      { i: 'file', n: 'spec.docx', sz: '280 KB', dim: '—', dur: '—', cam: '—', auth: 'Sam' }
    ];
    function render() {
      var active = Object.keys(cols).filter(function (k) { return cols[k]; });
      var lbl = { dim: 'Dimensions', dur: 'Duration', cam: 'Camera', auth: 'Authors' };
      var tb = '<span data-pin="1" class="demo-row-flex" style="gap:4px"><span class="muted">More columns…</span>' +
        Object.keys(cols).map(function (k) { return '<button class="mock-btn' + (cols[k] ? ' active' : '') + '" data-col="' + k + '">' + (cols[k] ? '&#10003; ' : '') + lbl[k] + '</button>'; }).join('') +
        '</span><div class="demo-spacer"></div><button class="mock-btn" data-pin="3" data-fit>&#8596; Auto-Fit</button>';
      var body = '<div class="mock-main"><table class="ve-table" style="margin:0" data-pin="2"><tr><th>Name</th><th>Size</th>' + active.map(function (k) { return '<th>' + lbl[k] + '</th>'; }).join('') + '</tr>' +
        rows.map(function (r) { return '<tr><td>' + ico(r.i, 12, 'var(--accent)') + ' ' + esc(r.n) + '</td><td class="muted">' + r.sz + '</td>' + active.map(function (k) { return '<td>' + esc(r[k]) + '</td>'; }).join('') + '</tr>'; }).join('') +
      '</table></div>';
      el.innerHTML = winChrome('SharpExplorer — Property Columns', 'D:\\Media', tb, body, 'IPropertyStore (2s timeout + 60s hung backoff)', active.length + ' extra columns');
      el.querySelectorAll('[data-col]').forEach(function (b) { b.addEventListener('click', function () { cols[b.dataset.col] = !cols[b.dataset.col]; render(); }); });
      el.querySelector('[data-fit]').addEventListener('click', function () { h.toast('Auto-fitted column widths to visible cell text'); });
      h.refreshPins();
    }
    render();
  };

  /* 11. heatmap-compact-duration */
  D['heatmap-compact-duration'] = function (el, f, h) {
    var heat = 'pill', compact = false, sel = { 0: true, 1: true };
    var rows = [
      { i: 'video', n: 'intro.mp4', age: '3m ago', bg: 'rgba(52,211,153,.16)', fg: '#34d399', sec: 134 },
      { i: 'audio', n: 'podcast.mp3', age: '2h ago', bg: 'rgba(96,165,250,.16)', fg: '#60a5fa', sec: 738 },
      { i: 'file', n: 'archive.log', age: '14d ago', bg: 'rgba(251,191,36,.12)', fg: '#fbbf24', sec: 0 },
      { i: 'file', n: 'legacy.doc', age: '2y ago', bg: 'rgba(139,152,171,.12)', fg: '#8b98ab', sec: 0 }
    ];
    function fmt(s) { return Math.floor(s / 60) + ':' + String(s % 60).padStart(2, '0'); }
    function render() {
      var total = rows.reduce(function (acc, r, i) { return acc + (sel[i] ? r.sec : 0); }, 0);
      var mediaCnt = rows.filter(function (r, i) { return sel[i] && r.sec > 0; }).length;
      var tb = ['off', 'pill', 'row'].map(function (m) { return '<button class="mock-btn' + (heat === m ? ' active' : '') + '" data-heat="' + m + '">Heat: ' + m + '</button>'; }).join('') +
        '<div class="demo-spacer"></div><button class="mock-btn' + (compact ? ' active' : '') + '" data-pin="2" data-cmp>' + (compact ? 'Compact (22px)' : 'Comfortable (30px)') + '</button>';
      var body = '<div class="mock-main mock-list">' + rows.map(function (r, i) {
        var style = 'padding:' + (compact ? '2px 8px' : '7px 8px') + ';cursor:pointer;' + (heat === 'row' ? 'background:' + r.bg + ';' : '');
        return '<div class="mock-row' + (sel[i] ? ' selected' : '') + '" data-r="' + i + '" style="' + style + '">' +
          '<input type="checkbox" ' + (sel[i] ? 'checked' : '') + ' style="pointer-events:none" />' + ico(r.i, 13, r.fg) +
          '<span style="flex:1">' + esc(r.n) + '</span>' +
          (heat === 'pill' ? '<span class="mock-pill" ' + (i === 0 ? 'data-pin="1"' : '') + ' style="background:' + r.bg + ';color:' + r.fg + '">' + r.age + '</span>' : '<span class="muted">' + r.age + '</span>') +
          (r.sec ? '<span class="mock-badge">' + fmt(r.sec) + '</span>' : '') + '</div>';
      }).join('') + '</div>';
      el.innerHTML = winChrome('SharpExplorer — Age Heatmap & Duration', 'D:\\Downloads', tb, body, 'Row height: ' + (compact ? '22px' : '30px'),
        '<span data-pin="3" class="mock-pill accent">' + (mediaCnt ? mediaCnt + ' media · ' + fmt(total) + ' total' : 'Select media rows') + '</span>');
      el.querySelectorAll('[data-heat]').forEach(function (b) { b.addEventListener('click', function () { heat = b.dataset.heat; render(); }); });
      el.querySelector('[data-cmp]').addEventListener('click', function () { compact = !compact; render(); });
      el.querySelectorAll('[data-r]').forEach(function (r) { r.addEventListener('click', function () { var i = +r.dataset.r; sel[i] = !sel[i]; render(); }); });
      h.refreshPins();
    }
    render();
  };

  /* 12. dual-pane-parity-compare */
  D['dual-pane-parity-compare'] = function (el, f, h) {
    var stacked = false, cmp = true, tcModal = false;
    function render() {
      var tb = '<button class="mock-btn' + (!stacked ? ' active' : '') + '" data-stk="0">' + ico('split', 12, 'currentColor') + ' Side-by-Side</button>' +
        '<button class="mock-btn' + (stacked ? ' active' : '') + '" data-stk="1">Stacked</button>' +
        '<button class="mock-btn' + (cmp ? ' active' : '') + '" data-pin="2" data-cmp>Shift+F2 Compare</button>' +
        '<div class="demo-spacer"></div><button class="mock-btn primary" data-pin="3" data-f5>F5 Copy Differences</button>';
      var body = '<div class="mock-main"><div class="' + (stacked ? '' : 'demo-grid-2') + '" style="' + (stacked ? 'display:flex;flex-direction:column;gap:8px' : '') + '">' +
        '<div class="mock-dialog" style="padding:8px;box-shadow:none">' +
          '<div class="demo-row-flex" style="margin-bottom:6px">' + ico('folder', 13, 'var(--folder)') + '<strong>Left</strong><span class="mock-pill accent">D:\\src\\app</span></div>' +
          '<div class="mock-row' + (cmp ? ' ok-row' : '') + '">' + ico('code', 12, 'var(--green)') + '<span style="flex:1">Program.cs</span>' + (cmp ? '<span class="mock-pill green">Newer</span>' : '') + '</div>' +
          '<div class="mock-row' + (cmp ? ' selected' : '') + '">' + ico('code', 12, 'var(--accent)') + '<span style="flex:1">Helper.cs</span>' + (cmp ? '<span class="mock-pill accent">Unique</span>' : '') + '</div>' +
          '<div class="mock-row">' + ico('file', 12, 'var(--muted)') + '<span style="flex:1">App.axaml</span><span class="muted">Same</span></div>' +
        '</div>' +
        '<div class="mock-dialog" style="padding:8px;box-shadow:none;border-color:var(--accent)">' +
          '<div class="demo-row-flex" data-pin="1" style="margin-bottom:6px">' + ico('folder', 13, 'var(--folder)') + '<strong>Right</strong><input class="mock-input" value="E:\\backup\\app" style="flex:1;height:22px" /></div>' +
          '<div class="mock-row' + (cmp ? ' warn-row' : '') + '">' + ico('code', 12, 'var(--amber)') + '<span style="flex:1">Program.cs</span>' + (cmp ? '<span class="mock-pill amber">Older</span>' : '') + '</div>' +
          '<div class="mock-row' + (cmp ? ' danger-row' : '') + '">' + ico('file', 12, 'var(--red)') + '<span style="flex:1">old.cfg</span>' + (cmp ? '<span class="mock-pill red">Only Right</span>' : '') + '</div>' +
          '<div class="mock-row">' + ico('file', 12, 'var(--muted)') + '<span style="flex:1">App.axaml</span><span class="muted">Same</span></div>' +
        '</div></div>' +
        (tcModal ? '<div class="mock-dialog" style="margin-top:8px;border-color:var(--accent)"><strong>TC Confirm: Copy 2 differing items to:</strong><div class="demo-row-flex" style="margin-top:6px"><input class="mock-input" value="E:\\backup\\app" style="flex:1" /><button class="mock-btn solid" data-ok>Confirm</button><button class="mock-btn" data-cancel>Cancel</button></div></div>' : '') +
      '</div>';
      el.innerHTML = winChrome('SharpExplorer — Dual Pane', 'D:\\src\\app  ⇄  E:\\backup\\app', tb, body, 'Secondary scroll, headers, preview & streaming SHA-256 fixed ✓', 'F5 / F6');
      el.querySelectorAll('[data-stk]').forEach(function (b) { b.addEventListener('click', function () { stacked = b.dataset.stk === '1'; render(); }); });
      el.querySelector('[data-cmp]').addEventListener('click', function () { cmp = !cmp; render(); });
      el.querySelector('[data-f5]').addEventListener('click', function () { tcModal = true; render(); });
      var ok = el.querySelector('[data-ok]'), cn = el.querySelector('[data-cancel]');
      if (ok) ok.addEventListener('click', function () { tcModal = false; h.toast('Queued 2 differing items → E:\\backup\\app'); render(); });
      if (cn) cn.addEventListener('click', function () { tcModal = false; render(); });
      h.refreshPins();
    }
    render();
  };

  /* 13. sidebar-cloud-libs-groups */
  D['sidebar-cloud-libs-groups'] = function (el, f, h) {
    var rail = false;
    var groups = [
      { title: 'Cloud & WSL', pin: 2, open: true, items: [['cloud', 'OneDrive'], ['cloud', 'Proton Drive'], ['terminal', 'Ubuntu (WSL)']] },
      { title: 'Client Alpha', pin: 3, open: true, items: [['folder', 'Design Assets'], ['file', 'Contracts']] }
    ];
    function render() {
      var tb = '<button class="mock-btn' + (rail ? ' active' : '') + '" data-pin="1" data-rail>' + (rail ? 'Expand Sidebar' : 'Icon-Rail (48px)') + '</button>' +
        '<button class="mock-btn primary" data-addg>+ Custom Group</button>';
      var body = '<div class="mock-body">' +
        '<div class="mock-sidebar" style="width:' + (rail ? '54px' : '215px') + ';transition:width .15s">' +
          (rail
            ? ['home', 'cloud', 'terminal', 'trash', 'folder'].map(function (i) { return '<div class="mock-row" style="justify-content:center">' + ico(i, 15, i === 'folder' ? 'var(--folder)' : 'var(--accent)') + '</div>'; }).join('')
            : groups.map(function (g, gi) {
                return '<div data-pin="' + g.pin + '"><div class="mock-row" data-tg="' + gi + '" style="font-weight:700;cursor:pointer;font-size:11px;color:var(--muted)">' + (g.open ? '&#9662;' : '&#9656;') + ' ' + esc(g.title) + '</div>' +
                  (g.open ? g.items.map(function (it) { return '<div class="mock-row" style="padding-left:16px;font-size:11.5px">' + ico(it[0], 13, it[0] === 'cloud' ? 'var(--accent)' : 'var(--folder)') + ' ' + esc(it[1]) + '</div>'; }).join('') : '') + '</div>';
              }).join('') +
              '<div class="mock-row" style="margin-top:4px;font-size:11.5px">' + ico('trash', 13, 'var(--muted)') + ' Recycle Bin</div>') +
        '</div>' +
        '<div class="mock-main">' +
          flow([{ icon: 'cloud', title: 'SyncRootManager', sub: 'OneDrive / Dropbox / Proton' }, { icon: 'terminal', tone: 'purple', title: 'WSL Distros', sub: '\\\\wsl.localhost\\*' }, { icon: 'folder', tone: 'amber', title: 'Custom Groups', sub: 'Drag-accepting' }]) +
          '<div class="demo-note">Background discovery keeps sidebar mount instant with zero placeholder hydration.</div>' +
        '</div></div>';
      el.innerHTML = winChrome('SharpExplorer — Sidebar Modules', 'Quick Access', tb, body, 'Drop targets active on sidebar ✓', rail ? '48px Icon Rail' : '215px Expanded');
      el.querySelector('[data-rail]').addEventListener('click', function () { rail = !rail; render(); });
      el.querySelectorAll('[data-tg]').forEach(function (n) { n.addEventListener('click', function () { groups[+n.dataset.tg].open = !groups[+n.dataset.tg].open; render(); }); });
      el.querySelector('[data-addg]').addEventListener('click', function () { groups.push({ title: 'Group #' + (groups.length + 1), pin: 0, open: true, items: [['folder', 'Drop folders here']] }); render(); });
      h.refreshPins();
    }
    render();
  };

  /* 14. git-column-propagation-actions */
  D['git-column-propagation-actions'] = function (el, f, h) {
    var files = [
      { n: 'src/Core/Catalog.cs', st: 'M' },
      { n: 'src/App/Canvas.cs', st: 'clean' },
      { n: 'docs/notes.md', st: '?' }
    ];
    function roll(prefix) {
      var hits = files.filter(function (x) { return x.n.indexOf(prefix) === 0 && x.st !== 'clean'; });
      if (hits.some(function (x) { return x.st === 'M'; })) return 'M';
      return hits.length ? '?' : 'clean';
    }
    function badge(s) {
      return s === 'M' ? '<span class="mock-pill amber">M</span>' : s === '?' ? '<span class="mock-pill accent">?</span>' : '<span class="mock-pill green">clean</span>';
    }
    function render() {
      var body = '<div class="mock-main mock-list">' +
        '<div class="mock-row" data-pin="1" style="font-weight:700;background:var(--surface2)">' + ico('folder', 14, 'var(--folder)') + '<span style="flex:1">src/ (propagated from children)</span>' + badge(roll('src/')) + '</div>' +
        files.map(function (it, i) {
          return '<div class="mock-row" style="padding-left:24px;cursor:pointer" data-cycle="' + i + '">' + ico('code', 13, 'var(--accent)') + '<span style="flex:1">' + esc(it.n) + '</span><span data-pin="' + (i === 0 ? '2' : '') + '">' + badge(it.st) + '</span></div>';
        }).join('') +
        '<div class="demo-note">Click any file row to cycle <code>clean → M → ?</code> and watch parent <strong>src/</strong> roll up live!</div>' +
      '</div>';
      el.innerHTML = winChrome('SharpExplorer — Git Integration', 'D:\\dev\\SharpExplorer', '', body,
        '<span data-pin="3" class="mock-pill accent">' + ico('git', 11, 'var(--accent)') + ' main · &#8593;2 &#8595;1</span>',
        '<span class="demo-row-flex" style="gap:5px"><button class="mock-btn" data-act="Fetch">Fetch</button><button class="mock-btn" data-act="Pull">Pull</button><button class="mock-btn primary" data-act="Push">Push</button></span>');
      el.querySelectorAll('[data-cycle]').forEach(function (r) { r.addEventListener('click', function () { var o = ['clean', 'M', '?'], it = files[+r.dataset.cycle]; it.st = o[(o.indexOf(it.st) + 1) % o.length]; render(); }); });
      el.querySelectorAll('[data-act]').forEach(function (b) { b.addEventListener('click', function () { h.toast('Ran git ' + b.dataset.act.toLowerCase() + ' asynchronously'); }); });
      h.refreshPins();
    }
    render();
  };

  /* 15. win32-enum-polish */
  D['win32-enum-polish'] = function (el, f, h) {
    var ini = true, sub = true, realSz = true;
    function render() {
      var tb = '<button class="mock-btn' + (ini ? ' active' : '') + '" data-i>desktop.ini Labels</button>' +
        '<button class="mock-btn' + (sub ? ' active' : '') + '" data-s>HasSubfolder Chevron</button>' +
        '<button class="mock-btn' + (realSz ? ' active' : '') + '" data-r>GetCompressedFileSizeW</button>';
      var body = '<div class="mock-main">' +
        compare('Raw Filesystem Output',
          fileRow('folder', 'var(--muted)', 'C:\\Users\\MSI\\Pictures', '▸ always shown even when empty') +
          fileRow('file', 'var(--amber)', 'EmptyLogs (WOF compressed)', '18.0 MB logical · 18.0 MB wrong guess'),
          'Polished Explorer Metadata',
          '<div data-pin="1">' + fileRow('folder', 'var(--folder)', ini ? 'Pictures (localized)' : 'C:\\Users\\MSI\\Pictures', 'Real path preserved') + '</div>' +
          '<div data-pin="2" style="margin-top:4px">' + fileRow('folder', 'var(--green)', 'EmptyLogs', sub ? 'Chevron hidden (no children)' : '▸ False chevron', '<span class="mock-pill green" data-pin="3">' + (realSz ? '4.2 MB real NTFS' : '18.0 MB guess') + '</span>') + '</div>') +
      '</div>';
      el.innerHTML = winChrome('Win32 Enumeration Polish', 'FindFirstFileExW + SHGetLocalizedName', tb, body, '30s SMB probe TTL cache', 'NoDrives policy aware');
      el.querySelector('[data-i]').addEventListener('click', function () { ini = !ini; render(); });
      el.querySelector('[data-s]').addEventListener('click', function () { sub = !sub; render(); });
      el.querySelector('[data-r]').addEventListener('click', function () { realSz = !realSz; render(); });
      h.refreshPins();
    }
    render();
  };

  /* 16. local-name-index-usn */
  D['local-name-index-usn'] = function (el, f, h) {
    var q = 'report', usn = 'Synced 0.2s ago';
    var pool = ['quarterly-report.pdf', 'bug-report-2026.md', 'ReportViewer.cs', 'crash-report.dmp', 'sales_report_q4.xlsx'];
    function render() {
      var hits = pool.filter(function (x) { return x.toLowerCase().indexOf(q.toLowerCase()) >= 0; });
      var tb = '<input class="mock-input" data-q value="' + esc(q) + '" placeholder="Search 4.8M entries…" style="flex:1" />' +
        '<span class="mock-pill green" data-pin="1">' + esc(usn) + '</span>' +
        '<button class="mock-btn primary" data-sync>USN Delta Sync</button>';
      var body = '<div class="mock-main">' +
        '<div class="demo-grid-2" style="margin-bottom:8px" data-pin="2">' +
          '<div class="mock-dialog" style="padding:8px;box-shadow:none">' + ico('zap', 13, 'var(--green)') + ' <strong>SoA NameIndex (9 B/entry)</strong><div class="mock-progress green" style="margin:5px 0"><span style="width:12%"></span></div><span class="muted">0.38s · 61 MB RAM</span></div>' +
          '<div class="mock-dialog" style="padding:8px;box-shadow:none">' + ico('drive', 13, 'var(--red)') + ' <strong>Disk Walk Baseline</strong><div class="mock-progress red" style="margin:5px 0"><span style="width:94%"></span></div><span class="muted">7.8s – 32s · I/O bound</span></div>' +
        '</div>' +
        '<div class="mock-list" data-pin="3">' + hits.map(function (x) { return fileRow('search', 'var(--accent)', x, 'Matched deduplicated UTF-8 pool', '<span class="mock-pill green">0.4 ms</span>'); }).join('') + '</div>' +
      '</div>';
      el.innerHTML = winChrome('SharpExplorer — NameIndex + USN', 'FSCTL_READ_UNPRIVILEGED_USN_JOURNAL', tb, body, 'Unprivileged (no admin needed)', hits.length + ' hits');
      var inp = el.querySelector('[data-q]'); inp.addEventListener('input', function () { q = inp.value; render(); var n = el.querySelector('[data-q]'); n.focus(); n.setSelectionRange(q.length, q.length); });
      el.querySelector('[data-sync]').addEventListener('click', function () { usn = 'USN delta: 14 dirs in 182 ms'; h.toast('Unprivileged USN Journal sync complete'); render(); });
      h.refreshPins();
    }
    render();
  };

  /* 17. everything-ipc */
  D['everything-ipc'] = function (el, f, h) {
    var mode = 'everything';
    function render() {
      var tb = '<button class="mock-btn' + (mode === 'everything' ? ' active' : '') + '" data-pin="1" data-m="everything">' + ico('zap', 12, 'var(--green)') + ' Everything 1.5a IPC</button>' +
        '<button class="mock-btn' + (mode === 'walk' ? ' active' : '') + '" data-m="walk">Local Disk Walk</button>' +
        '<div class="demo-spacer"></div><span class="mock-pill ' + (mode === 'everything' ? 'green' : 'amber') + '">' + (mode === 'everything' ? '4 ms · WM_COPYDATA' : '2,840 ms · scanning…') + '</span>';
      var body = '<div class="mock-main">' +
        flow([{ icon: 'folder', title: 'Open Folder', sub: 'D:\\dev\\SharpExplorer' }, { icon: 'zap', tone: mode === 'everything' ? 'green' : 'amber', title: mode === 'everything' ? 'QUERY2W IPC' : 'Recursive Walk', sub: mode === 'everything' ? '1500ms timeout' : 'I/O bound' }, { icon: 'drive', tone: 'purple', title: 'Batched Sizes', sub: '10s cache' }]) +
        '<div class="mock-list" style="margin-top:8px" data-pin="2">' +
          fileRow('folder', 'var(--folder)', 'node_modules', 'parent:"D:\\dev\\SharpExplorer" folder:', '<strong>' + (mode === 'everything' ? '1.42 GB' : 'calculating…') + '</strong>') +
          fileRow('folder', 'var(--folder)', 'bin\\Release', 'Cached until F5 refresh', '<strong>' + (mode === 'everything' ? '6.81 GB' : 'calculating…') + '</strong>') +
        '</div>' +
        '<div class="viz-callout-strip" data-pin="3">' + ico('sliders', 13, 'var(--accent)') + '<span>Zero SDK DLL needed — talks straight to running Everything 1.4/1.5a via <code>WM_COPYDATA</code> (64 MiB cap).</span></div>' +
      '</div>';
      el.innerHTML = winChrome('Everything IPC Bridge', 'EVERYTHING_TASKBAR_NOTIFICATION', tb, body, 'Message-only HWND receiver', mode === 'everything' ? 'Instant' : 'Slow walk');
      el.querySelectorAll('[data-m]').forEach(function (b) { b.addEventListener('click', function () { mode = b.dataset.m; render(); }); });
      h.refreshPins();
    }
    render();
  };

  /* 18. search-kinds-aqs-path */
  D['search-kinds-aqs-path'] = function (el, f, h) {
    var q = 'kind:image';
    var items = [
      { i: 'image', n: 'cover.png', k: 'image', e: 'png', p: 'docs\\readme', content: 'brand' },
      { i: 'file', n: 'budget-2026.xlsx', k: 'doc', e: 'xlsx', p: 'finance\\q4', content: 'budget' },
      { i: 'video', n: 'demo.mp4', k: 'video', e: 'mp4', p: 'media\\clips', content: 'demo' },
      { i: 'file', n: 'temp.tmp', k: 'other', e: 'tmp', p: 'cache\\old', content: '' }
    ];
    function render() {
      var list = items.filter(function (x) {
        if (!q.trim()) return true; var ql = q.toLowerCase();
        if (ql === 'kind:image') return x.k === 'image';
        if (ql === 'ext:xlsx') return x.e === 'xlsx';
        if (ql === '-ext:tmp') return x.e !== 'tmp';
        if (ql === 'content:budget') return x.content.indexOf('budget') >= 0;
        return x.n.toLowerCase().indexOf(ql) >= 0;
      });
      var tb = '<input class="mock-input" data-q value="' + esc(q) + '" style="flex:1" />' +
        '<span data-pin="1" class="demo-row-flex" style="gap:4px">' + ['kind:image', 'ext:xlsx', '-ext:tmp', 'content:budget', ''].map(function (c) {
          return '<button class="mock-btn' + (q === c ? ' active' : '') + '" data-chip="' + c + '">' + (c || 'All') + '</button>';
        }).join('') + '</span>';
      var body = '<div class="mock-main"><table class="ve-table" style="margin:0" data-pin="3"><tr><th>Name</th><th>Path (real SortKey.Path)</th><th>Kind</th></tr>' +
        list.map(function (x) { return '<tr><td>' + ico(x.i, 12, 'var(--accent)') + ' ' + esc(x.n) + '</td><td class="muted">' + esc(x.p) + '</td><td><span class="mock-pill">' + x.k + '</span></td></tr>'; }).join('') +
      '</table><div class="demo-note" data-pin="2">Search History (last 10) + <code>%ENV%</code> / <code>~</code> token expansion fixed in <code>AddressBarEngine</code> ✓</div></div>';
      el.innerHTML = winChrome('SharpExplorer — Search Kinds & AQS', 'FilterBox', tb, body, 'NFD→NFC planned', list.length + ' match(es)');
      el.querySelectorAll('[data-chip]').forEach(function (b) { b.addEventListener('click', function () { q = b.dataset.chip; render(); }); });
      el.querySelector('[data-q]').addEventListener('input', function (e) { q = e.target.value; render(); });
      h.refreshPins();
    }
    render();
  };

  /* 19. fast-ntfs-recycle-and-view */
  D['fast-ntfs-recycle-and-view'] = function (el, f, h) {
    var tab = 'router', quotaMb = 25000;
    var bin = [
      { id: 1, n: 'old-installer.exe', from: 'C:\\Users\\MSI\\Downloads', dt: 'Today 09:12', sz: '64 MB' },
      { id: 2, n: 'draft-v1', from: 'D:\\dev\\notes', dt: 'Yesterday', sz: '12 MB' }
    ];
    function render() {
      var body = tab === 'router'
        ? '<div class="mock-list" data-pin="1">' +
            fileRow('zap', 'var(--green)', 'D:\\Projects\\build (Local NTFS)', 'Direct O(1) $R/$I v2 rename — shipped!', '<span class="mock-pill green">FIXED ✓</span>', 'ok-row') +
            fileRow('cloud', 'var(--amber)', 'OneDrive\\Video.mp4 (Cloud Placeholder)', 'Routes to SHFileOperationW (zero hydration)', '<span class="mock-pill amber">Shell fallback</span>', 'warn-row') +
            fileRow('usb', 'var(--amber)', 'E:\\Photos (USB FAT32)', 'Non-NTFS volume uses shell recycle', '<span class="mock-pill amber">Shell fallback</span>', 'warn-row') +
            fileRow('trash', 'var(--red)', 'Shift+Delete pressed', 'Shows confirmation modal → permanent delete', '<span class="mock-pill red">Confirmed ✓</span>', 'danger-row') +
          '</div>'
        : '<div><div class="demo-row-flex" data-pin="3" style="margin-bottom:8px">' +
            '<button class="mock-btn primary" data-restore>Restore All</button><button class="mock-btn danger" data-empty>Empty Bin</button>' +
            '<div class="demo-spacer"></div><label data-pin="4" class="muted" style="font-size:11px">Quota: <strong>' + Math.round(quotaMb / 1000) + ' GB</strong> <input type="range" min="1000" max="60000" step="1000" value="' + quotaMb + '" data-quota /></label></div>' +
            '<table class="ve-table" style="margin:0" data-pin="2"><tr><th>Name</th><th>Deleted From</th><th>Date Deleted</th><th>Size</th></tr>' +
              (bin.length ? bin.map(function (b) { return '<tr><td>' + ico('trash', 12, 'var(--muted)') + ' ' + esc(b.n) + '</td><td class="muted">' + esc(b.from) + '</td><td>' + b.dt + '</td><td>' + b.sz + '</td></tr>'; }).join('') : '<tr><td colspan="4" class="muted">Recycle Bin is empty.</td></tr>') +
            '</table></div>';
      var tb = '<button class="mock-btn' + (tab === 'router' ? ' active' : '') + '" data-t="router">' + ico('shield', 12, 'var(--green)') + ' Delete Safety Router</button>' +
        '<button class="mock-btn' + (tab === 'bin' ? ' active' : '') + '" data-pin="2" data-t="bin">' + ico('trash', 12, 'currentColor') + ' Recycle Bin View (' + bin.length + ')</button>' +
        '<span class="mock-pill" data-pin="3" style="margin-left:auto">Restore / Empty</span><span class="mock-pill" data-pin="4">Quota: ' + Math.round(quotaMb / 1000) + ' GB</span>';
      el.innerHTML = winChrome('SharpExplorer — Safe Recycle Bin', '$Recycle.Bin\\<SID>', tb, '<div class="mock-main">' + body + '</div>', 'Delete→Recycle & Shift+Delete confirm FIXED ✓', 'Pending: Recycle Bin viewer UI');
      el.querySelectorAll('[data-t]').forEach(function (b) { b.addEventListener('click', function () { tab = b.dataset.t; render(); }); });
      var qr = el.querySelector('[data-quota]'); if (qr) qr.addEventListener('input', function () { quotaMb = +qr.value; render(); });
      var rst = el.querySelector('[data-restore]'); if (rst) rst.addEventListener('click', function () { h.toast('Restored ' + bin.length + ' item(s) via direct $R rename'); bin = []; render(); });
      var emp = el.querySelector('[data-empty]'); if (emp) emp.addEventListener('click', function () { h.toast('Emptied Recycle Bin'); bin = []; render(); });
      h.refreshPins();
    }
    render();
  };

  /* 20. ifileoperation-uac-fallback */
  D['ifileoperation-uac-fallback'] = function (el, f, h) {
    var step = 0;
    function render() {
      var msgs = [
        'Ready: Copy D:\\Tools\\MyPlugin (48 files) → C:\\Program Files\\MyPlugin',
        '1. FastCopy hit AccessDenied on mkdir C:\\Program Files\\MyPlugin',
        '2. BlockedDirectoryFallbackPlanner collapsed 48 child jobs → 1 whole root',
        '3. Handed whole root to IFileOperation (SetOwnerWindow bound) → UAC succeeded!'
      ];
      var tb = '<button class="mock-btn primary" data-run>' + ico('shield', 12, 'currentColor') + ' Copy Folder to C:\\Program Files</button><button class="mock-btn" data-rst>Reset</button>';
      var body = '<div class="mock-main">' +
        flow([
          { icon: 'folder', tone: step === 1 ? 'red' : '', title: '1. mkdir Denied', sub: 'AccessDenied' },
          { icon: 'zap', tone: step >= 2 ? 'amber' : '', title: '2. Collapse Root', sub: step >= 2 ? '48 → 1 job' : 'Pending' },
          { icon: 'shield', tone: step >= 3 ? 'green' : '', title: '3. IFileOperation', sub: step >= 3 ? 'UAC Centered' : 'Idle' }
        ]) +
        '<div class="viz-callout-strip ' + (step === 1 ? 'amber' : step === 3 ? 'green' : '') + '" data-pin="1">' + ico(step === 3 ? 'check' : 'shield', 13, step === 3 ? 'var(--green)' : 'var(--accent)') + '<span>' + esc(msgs[step]) + '</span></div>' +
        '<div class="demo-grid-2" style="margin-top:8px">' +
          '<div class="mock-dialog" data-pin="2" style="padding:8px;box-shadow:none"><strong>Queued Jobs:</strong> ' + (step >= 2 ? '48 &rarr; 1 whole root' : '48 individual files') + '</div>' +
          '<div class="mock-dialog" data-pin="3" style="padding:8px;box-shadow:none"><strong>DIALOG_OWNER:</strong> ' + (step >= 3 ? 'Bound to MainWindow HWND' : 'Unbound') + '</div>' +
        '</div></div>';
      el.innerHTML = winChrome('SharpExplorer — UAC Shell Elevation', 'C:\\Program Files', tb, body, 'engine_guard timeout protects non-Explorer sessions', 'Step ' + step + ' / 3');
      el.querySelector('[data-run]').addEventListener('click', function () {
        step = 1; render();
        setTimeout(function () { step = 2; render(); }, 650);
        setTimeout(function () { step = 3; h.toast('Elevated whole folder cleanly via IFileOperation'); render(); }, 1350);
      });
      el.querySelector('[data-rst]').addEventListener('click', function () { step = 0; render(); });
      h.refreshPins();
    }
    render();
  };

  /* 21. file-in-use-dialog */
  D['file-in-use-dialog'] = function (el, f, h) {
    var phase = 'locked';
    function render() {
      var apps = phase === 'clear' ? [] : [
        { i: 'code', name: 'Visual Studio Code', detail: '3 procs · PID 4812, 5019, 6102', kind: 'File lock' },
        { i: 'terminal', name: 'PowerShell 7', detail: 'PID 9920 · CWD inside folder', kind: 'CWD lock' }
      ];
      el.innerHTML =
        '<div class="mock-dialog" style="max-width:560px;margin:0 auto">' +
          '<div class="demo-row-flex" style="margin-bottom:8px">' + ico(phase === 'clear' ? 'check' : 'lock', 16, phase === 'clear' ? 'var(--green)' : 'var(--amber)') +
          '<strong>' + (phase === 'clear' ? 'File is now unlocked — ready to retry!' : 'Cannot delete "dev-workspace" — In use by 2 apps') + '</strong></div>' +
          '<div class="mock-list" data-pin="1" style="margin:8px 0">' +
            (apps.length ? apps.map(function (a) { return fileRow(a.i, 'var(--amber)', a.name, a.detail, '<span class="mock-pill amber">' + a.kind + '</span>', 'warn-row'); }).join('') :
              fileRow('check', 'var(--green)', 'All blocking handles released', 'RestartManagerInspector uses NativeAOT-safe [LibraryImport] ✓', '<span class="mock-pill green">Clear</span>', 'ok-row')) +
          '</div>' +
          '<div class="demo-row-flex">' +
            (phase === 'locked' ? '<button class="mock-btn primary" data-pin="2" data-close>Close programs (WM_CLOSE)</button>' : '') +
            (phase === 'escalate' ? '<button class="mock-btn danger" data-pin="2" data-force>Force close (still locked)</button>' : '') +
            '<div class="demo-spacer"></div>' +
            '<button class="mock-btn" data-pin="3" data-retry ' + (phase === 'clear' ? 'style="border-color:var(--green);color:var(--green)"' : '') + '>Retry</button>' +
            '<button class="mock-btn" data-rst>Reset</button>' +
          '</div></div>';
      var cb = el.querySelector('[data-close]'); if (cb) cb.addEventListener('click', function () { phase = 'escalate'; h.toast('WM_CLOSE sent; 1 process stayed open → Force Close unlocked'); render(); });
      var fb = el.querySelector('[data-force]'); if (fb) fb.addEventListener('click', function () { phase = 'clear'; h.toast('Force-closed non-system blockers'); render(); });
      el.querySelector('[data-retry]').addEventListener('click', function () { h.toast(phase === 'clear' ? 'Retry succeeded!' : 'Still locked — close apps first'); });
      el.querySelector('[data-rst]').addEventListener('click', function () { phase = 'locked'; render(); });
      h.refreshPins();
    }
    render();
  };

  /* 22. transfer-resilience-status-center */
  D['transfer-resilience-status-center'] = function (el, f, h) {
    var paused = false, cap = 500, pct = 64, showResume = false, queued = true;
    function render() {
      var pts = paused ? '0,34 60,34 120,34 180,34 240,34' : '0,28 40,18 80,14 120,21 160,10 200,13 240,11';
      el.innerHTML =
        '<div class="mock-dialog">' +
          '<div class="demo-row-flex" style="margin-bottom:8px">' + ico('zap', 15, 'var(--accent)') + '<strong>Status Center · Serial Queue</strong><div class="demo-spacer"></div>' +
            '<button class="mock-btn" data-pin="3" data-crash>Simulate Crash &rarr; Resume</button></div>' +
          '<div class="mock-dialog" style="padding:10px;box-shadow:none;margin-bottom:8px">' +
            '<div class="demo-row-flex" style="margin-bottom:5px">' + ico('copy', 13, 'var(--accent)') + '<strong>Copy: Photos (3.3 GB) &rarr; E:\\Backup</strong>' +
              '<span class="mock-pill ' + (paused ? 'amber' : 'accent') + '">' + (paused ? 'Paused' : Math.min(cap, 412) + ' MB/s') + '</span>' +
              '<div class="demo-spacer"></div><button class="mock-btn" data-pin="1" data-pause>' + (paused ? '&#9654; Resume' : '&#10074;&#10074; Pause') + '</button></div>' +
            '<div class="mock-progress ' + (paused ? 'amber' : '') + '"><span style="width:' + pct + '%"></span></div>' +
            '<div class="demo-row-flex" style="margin-top:8px">' +
              '<svg data-pin="2" viewBox="0 0 240 38" width="220" height="36" style="background:var(--bg);border-radius:6px;border:1px solid var(--border)"><polyline fill="none" stroke="' + (paused ? '#fbbf24' : '#60a5fa') + '" stroke-width="2" points="' + pts + '"/></svg>' +
              '<label class="muted" style="font-size:11px">Shared Cap: <strong>' + (cap >= 500 ? 'Unlimited' : cap + ' MB/s') + '</strong> <input type="range" min="20" max="500" step="20" value="' + cap + '" data-cap /></label>' +
            '</div>' +
          '</div>' +
          (queued ? '<div class="mock-row">' + ico('drive', 12, 'var(--muted)') + '<span style="flex:1">Queued: Move Releases &rarr; \\\\nas\\drop</span><button class="mock-btn primary" data-runnow>&#9654; Run now</button></div>' : '') +
          (showResume ? '<div class="mock-row warn-row" data-pin="3" style="margin-top:6px"><span style="flex:1"><strong>Interrupted transfer found (.jrn)</strong> — 1,402 of 2,000 files verified</span><button class="mock-btn ok" data-resok>Resume</button><button class="mock-btn" data-resno>Discard</button></div>' : '') +
          '<div class="demo-note" data-pin="4">FIXED: <code>VerifyFilesQuick</code> tail sampling, <code>SharedRateLimiter</code>, &amp; <code>DetectDiskKind</code> ✓ · Pending: <code>ITaskbarList3</code> + 20 Hz timer.</div>' +
        '</div>';
      el.querySelector('[data-pause]').addEventListener('click', function () { paused = !paused; render(); });
      el.querySelector('[data-cap]').addEventListener('input', function (e) { cap = +e.target.value; render(); });
      var rn = el.querySelector('[data-runnow]'); if (rn) rn.addEventListener('click', function () { queued = false; h.toast('Started queued job immediately in parallel'); render(); });
      el.querySelector('[data-crash]').addEventListener('click', function () { showResume = true; render(); });
      var ok = el.querySelector('[data-resok]'); if (ok) ok.addEventListener('click', function () { showResume = false; h.toast('Resumed skipping 1,402 completed files'); render(); });
      var no = el.querySelector('[data-resno]'); if (no) no.addEventListener('click', function () { showResume = false; render(); });
      h.refreshPins();
    }
    render();
  };

  /* 23. enhanced-conflict-dialog */
  D['enhanced-conflict-dialog'] = function (el, f, h) {
    var choices = ['replace', 'rename'], custom = 'notes-final.md';
    function render() {
      el.innerHTML =
        '<div class="mock-dialog">' +
          '<div class="demo-row-flex" data-pin="1" style="margin-bottom:10px">' + ico('alert', 15, 'var(--amber)') + '<strong>2 File Conflicts Found</strong><div class="demo-spacer"></div>' +
            '<button class="mock-btn" data-all="replace">Replace All</button>' +
            '<button class="mock-btn" data-all="skip">Skip All</button>' +
            '<button class="mock-btn primary" data-all="newer">Smart: Newer Only</button></div>' +
          '<div class="viz-file-row" data-pin="2" style="flex-wrap:wrap">' +
            ico('file', 16, 'var(--green)') +
            '<div class="viz-file-meta"><div class="viz-file-name">report.pdf</div><div class="viz-file-sub">Src: 4.8 MB · Today 09:10 <span class="mock-pill green">Newer</span> | Dst: 4.1 MB · Yesterday</div></div>' +
            '<select class="select-sm" style="max-width:130px" data-ch="0"><option value="replace"' + (choices[0] === 'replace' ? ' selected' : '') + '>Replace</option><option value="skip"' + (choices[0] === 'skip' ? ' selected' : '') + '>Skip</option><option value="keep"' + (choices[0] === 'keep' ? ' selected' : '') + '>Keep both</option><option value="rename"' + (choices[0] === 'rename' ? ' selected' : '') + '>Copy as…</option></select>' +
          '</div>' +
          '<div class="viz-file-row" style="flex-wrap:wrap;margin-top:6px">' +
            ico('code', 16, 'var(--amber)') +
            '<div class="viz-file-meta"><div class="viz-file-name">notes.md</div><div class="viz-file-sub">Src: 12 KB · Dec 20 | Dst: 18 KB · Today <span class="mock-pill amber">Dest newer</span></div></div>' +
            '<select class="select-sm" style="max-width:130px" data-ch="1"><option value="replace"' + (choices[1] === 'replace' ? ' selected' : '') + '>Replace</option><option value="skip"' + (choices[1] === 'skip' ? ' selected' : '') + '>Skip</option><option value="keep"' + (choices[1] === 'keep' ? ' selected' : '') + '>Keep both</option><option value="rename"' + (choices[1] === 'rename' ? ' selected' : '') + '>Copy as…</option></select>' +
            (choices[1] === 'rename' ? '<input class="mock-input" data-pin="3" data-cust value="' + esc(custom) + '" style="width:160px" />' : '') +
          '</div></div>';
      el.querySelectorAll('[data-all]').forEach(function (b) { b.addEventListener('click', function () { var v = b.dataset.all; choices = v === 'newer' ? ['replace', 'skip'] : [v, v]; h.toast('Applied: ' + b.textContent); render(); }); });
      el.querySelectorAll('[data-ch]').forEach(function (s) { s.addEventListener('change', function () { choices[+s.dataset.ch] = s.value; render(); }); });
      var ci = el.querySelector('[data-cust]'); if (ci) ci.addEventListener('input', function () { custom = ci.value; });
      h.refreshPins();
    }
    render();
  };

  /* 24. inline-rename-multi-flatten-redo */
  D['inline-rename-multi-flatten-redo'] = function (el, f, h) {
    var tpl = 'vacation_{n:02}.jpg';
    var orig = ['IMG_4021.jpg', 'IMG_4022.jpg', 'IMG_4023.jpg'];
    function preview(i) { return tpl.replace('{n:02}', String(i + 1).padStart(2, '0')).replace('{today}', '2026-12-26'); }
    function render() {
      var extWarn = !tpl.toLowerCase().endsWith('.jpg');
      var tb = '<input class="mock-input" data-pin="1" data-tpl value="' + esc(tpl) + '" style="width:230px" />' +
        '<span class="demo-row-flex" data-pin="2" style="gap:4px">' + ['{n:02}', '{today}'].map(function (tok) { return '<button class="mock-btn" data-tok="' + tok + '">+ ' + tok + '</button>'; }).join('') + '</span>' +
        '<div class="demo-spacer"></div><button class="mock-btn" data-redo>Ctrl+Y Redo</button>';
      var body = '<div class="mock-main mock-list">' +
        orig.map(function (o, i) { return fileRow('image', 'var(--purple)', o + '  →  ' + preview(i), 'Live mirrored preview', '<span class="mock-pill accent">#' + (i + 1) + '</span>'); }).join('') +
        (extWarn ? '<div class="viz-callout-strip amber" data-pin="3">' + ico('alert', 13, 'var(--amber)') + '<span>Changing extension (.jpg &rarr; ' + esc((tpl.match(/\.[^.]+$/) || ['none'])[0]) + ') may make files unusable.</span></div>'
          : '<div class="demo-note" data-pin="3">Ctrl+Y Redo &amp; Bulk Rename multi-selection scope fixed ✓ · Try removing <code>.jpg</code> to trigger the warning.</div>') +
      '</div>';
      el.innerHTML = winChrome('SharpExplorer — Inline Multi-Rename', 'D:\\Photos\\Trip', tb, body, 'Two-phase swap avoids A→B / B→A collisions', orig.length + ' selected');
      var inp = el.querySelector('[data-tpl]'); inp.addEventListener('input', function () { tpl = inp.value; render(); var n = el.querySelector('[data-tpl]'); n.focus(); n.setSelectionRange(tpl.length, tpl.length); });
      el.querySelectorAll('[data-tok]').forEach(function (b) { b.addEventListener('click', function () { tpl = tpl.replace(/(\.[^.]+)?$/, '_' + b.dataset.tok + '$1'); render(); }); });
      el.querySelector('[data-redo]').addEventListener('click', function () { h.toast('Re-applied last undone rename via UndoStack.PopRedo()'); });
      h.refreshPins();
    }
    render();
  };

  /* 25. file-shelf */
  D['file-shelf'] = function (el, f, h) {
    var folder = 'A', shelf = ['spec.pdf'];
    var map = { A: [['file', 'spec.pdf'], ['image', 'icon.svg']], B: [['file', 'budget.xlsx'], ['code', 'notes.md']], C: [['video', 'clip.mp4'], ['image', 'photo.jpg']] };
    function render() {
      var tb = '<span data-pin="1" class="demo-row-flex" style="gap:4px"><span class="muted">Browse:</span>' +
        ['A', 'B', 'C'].map(function (k) { return '<button class="mock-btn' + (folder === k ? ' active' : '') + '" data-f="' + k + '">' + ico('folder', 12, 'var(--folder)') + ' Folder ' + k + '</button>'; }).join('') + '</span>';
      var body = '<div class="mock-body">' +
        '<div class="mock-main mock-list">' + map[folder].map(function (it) {
          var inS = shelf.indexOf(it[1]) >= 0;
          return fileRow(it[0], 'var(--accent)', it[1], 'From Folder ' + folder, '<button class="mock-btn' + (inS ? ' ok' : '') + '" data-add="' + esc(it[1]) + '">' + (inS ? '&#10003; Staged' : '+ Shelf') + '</button>');
        }).join('') + '</div>' +
        '<div class="mock-sidebar" style="width:215px;border-right:0;border-left:1px solid var(--border)" data-pin="2">' +
          '<div class="demo-row-flex">' + ico('archive', 13, 'var(--accent)') + '<strong>Shelf Basket (' + shelf.length + ')</strong></div>' +
          (shelf.length ? shelf.map(function (s, i) { return '<div class="mock-row" style="padding:3px 6px">' + ico('file', 11, 'var(--muted)') + '<span style="flex:1">' + esc(s) + '</span><button class="mock-btn" data-rm="' + i + '" style="padding:0 5px">&times;</button></div>'; }).join('') : '<span class="muted">Empty basket</span>') +
          '<div class="demo-row-flex" data-pin="3" style="margin-top:6px"><button class="mock-btn primary" data-op="Copy">Copy All</button><button class="mock-btn" data-op="Move">Move All</button></div>' +
        '</div></div>';
      el.innerHTML = winChrome('SharpExplorer — File Shelf (Ctrl+Shift+S)', 'D:\\Folder-' + folder, tb, body, 'Persists across tab & folder navigation', shelf.length + ' staged');
      el.querySelectorAll('[data-f]').forEach(function (b) { b.addEventListener('click', function () { folder = b.dataset.f; render(); }); });
      el.querySelectorAll('[data-add]').forEach(function (b) { b.addEventListener('click', function () { if (shelf.indexOf(b.dataset.add) < 0) shelf.push(b.dataset.add); render(); }); });
      el.querySelectorAll('[data-rm]').forEach(function (b) { b.addEventListener('click', function () { shelf.splice(+b.dataset.rm, 1); render(); }); });
      el.querySelectorAll('[data-op]').forEach(function (b) { b.addEventListener('click', function () { h.toast(b.dataset.op + ' ' + shelf.length + ' staged item(s) → Folder ' + folder); shelf = []; render(); }); });
      h.refreshPins();
    }
    render();
  };

  /* 26. native-context-menu-sta */
  D['native-context-menu-sta'] = function (el, f, h) {
    var classic = false, replacements = 0, hanging = false;
    function render() {
      el.innerHTML =
        '<div class="demo-row-flex" style="align-items:flex-start">' +
          '<div class="mock-menu" style="min-width:255px">' +
            (!classic ? '<div class="demo-row-flex" data-pin="1" style="justify-content:space-around;padding:4px 0 6px;border-bottom:1px solid var(--border)"><button class="mock-btn" data-q="Cut" title="Cut">' + ico('scissors', 13, 'currentColor') + '</button><button class="mock-btn" data-q="Copy" title="Copy">' + ico('copy', 13, 'currentColor') + '</button><button class="mock-btn" data-q="Rename" title="Rename">' + ico('code', 13, 'currentColor') + '</button><button class="mock-btn" data-q="Share" title="Share">' + ico('link', 13, 'currentColor') + '</button><button class="mock-btn danger" data-q="Delete" title="Delete">' + ico('trash', 13, 'currentColor') + '</button></div>' : '') +
            '<button class="mock-menu-item" data-pin="2" data-q="Open With"><span>' + ico('globe', 12, 'var(--accent)') + ' Open with</span><span class="muted">&rsaquo;</span></button>' +
            '<button class="mock-menu-item" data-q="Send To"><span>' + ico('arrowRight', 12, 'var(--muted)') + ' Send to (OLE IDropTarget)</span><span class="muted">&rsaquo;</span></button>' +
            (classic ? '<div class="mock-menu-sep"></div><button class="mock-menu-item" data-q="7-Zip"><span>' + ico('archive', 12, 'var(--amber)') + ' 7-Zip &rsaquo;</span></button><button class="mock-menu-item" data-q="Git Bash"><span>' + ico('git', 12, 'var(--accent)') + ' Git Bash Here</span></button>' : '') +
            '<div class="mock-menu-sep"></div>' +
            '<button class="mock-menu-item" data-pin="3" data-toggle><strong>' + (classic ? '&larr; Back to Fluent Menu' : 'Show more options (Shift+RC)') + '</strong></button>' +
          '</div>' +
          '<div class="mock-dialog" style="flex:1;min-width:240px;box-shadow:none">' +
            '<div class="demo-row-flex" style="margin-bottom:8px">' + ico('shield', 14, hanging ? 'var(--red)' : 'var(--green)') + '<strong>STA Menu Watchdog</strong><span class="mock-pill ' + (hanging ? 'red' : 'green') + '" data-pin="4">Replacements: ' + replacements + '</span></div>' +
            flow([{ icon: 'mouseRight', title: 'Right Click', sub: '120ms ext cap' }, { icon: 'shield', tone: hanging ? 'red' : 'green', title: '3s Watchdog', sub: hanging ? 'Hung!' : 'Healthy' }, { icon: 'zap', tone: 'purple', title: 'Auto-Replace', sub: 'Leak & respawn' }]) +
            '<button class="mock-btn danger" style="margin-top:8px" data-hang ' + (hanging ? 'disabled' : '') + '>Simulate 3s Hung Shell Extension</button>' +
          '</div></div>';
      el.querySelectorAll('[data-q]').forEach(function (b) { b.addEventListener('click', function () { h.toast('Invoked: ' + b.dataset.q); }); });
      el.querySelector('[data-toggle]').addEventListener('click', function () { classic = !classic; render(); });
      el.querySelector('[data-hang]').addEventListener('click', function () { hanging = true; render(); setTimeout(function () { hanging = false; replacements++; h.toast('Replaced hung Menu STA lane cleanly (UI never froze!)'); render(); }, 950); });
      h.refreshPins();
    }
    render();
  };

  /* 27. right-drag-deferred-dnd (SHOWCASE — SHIPPED IN WORKSPACE!) */
  D['right-drag-deferred-dnd'] = function (el, f, h) {
    var btn = 'right', src = 'same', plainMode = 'os', dropped = false, lastAction = null;
    function defAction() {
      if (src === 'same-folder' || src === 'archive') return 'copy';
      if (plainMode === 'copy') return 'copy';
      if (plainMode === 'move') return 'move';
      return src === 'same' ? 'move' : 'copy';
    }
    function render() {
      var def = defAction();
      var badgeIcon = def === 'move' ? 'arrowRight' : 'copy';
      var badgeText = src === 'same-folder' ? '+ Duplicate here' : (def === 'move' ? '→ Move here' : '+ Copy here');
      var srcPath = src === 'archive' ? 'D:\\release.zip::docs' : 'D:\\Projects\\Alpha';
      var dstPath = src === 'cross' ? 'E:\\Backup\\Alpha' : (src === 'same-folder' ? 'D:\\Projects\\Alpha' : 'D:\\Projects\\Beta');
      var tb =
        '<button class="mock-btn' + (btn === 'left' ? ' active' : '') + '" data-b="left">' + ico('mouseLeft', 13, 'currentColor') + ' Left Drag</button>' +
        '<button class="mock-btn' + (btn === 'right' ? ' active' : '') + '" data-pin="1" data-b="right">' + ico('mouseRight', 13, 'currentColor') + ' Right Drag</button>' +
        '<select class="select-sm" style="max-width:140px" data-plain><option value="os"' + (plainMode === 'os' ? ' selected' : '') + '>PlainDrag: OS default</option><option value="move"' + (plainMode === 'move' ? ' selected' : '') + '>Always move</option><option value="copy"' + (plainMode === 'copy' ? ' selected' : '') + '>Always copy</option></select>' +
        '<select class="select-sm" data-pin="3" style="max-width:165px" data-src><option value="same"' + (src === 'same' ? ' selected' : '') + '>Same Volume (C→C / D→D)</option><option value="cross"' + (src === 'cross' ? ' selected' : '') + '>Cross Volume (D→E)</option><option value="same-folder"' + (src === 'same-folder' ? ' selected' : '') + '>Same Folder (Duplicate)</option><option value="archive"' + (src === 'archive' ? ' selected' : '') + '>Archive (Deferred WIP)</option></select>' +
        '<button class="mock-btn solid" data-drop>Drop Here</button>';
      var body = '<div class="mock-main">' +
        '<div class="viz-drag-stage">' +
          '<div class="viz-drop-zone">' +
            '<div class="demo-row-flex" style="font-size:11px;color:var(--muted)">' + ico('folder', 12, 'var(--folder)') + '<strong>Source</strong></div>' +
            '<div class="viz-drag-ghost">' + ico(src === 'archive' ? 'archive' : 'file', 14, 'var(--accent)') + '<span>Proposal.pdf</span><span class="mock-pill ' + (def === 'move' ? 'amber' : 'accent') + '" data-pin="2">' + ico(badgeIcon, 10, 'currentColor') + ' ' + esc(badgeText) + '</span></div>' +
            '<div class="muted" style="font-size:10px">' + esc(srcPath) + '</div>' +
          '</div>' +
          mouseDragSvg(btn, btn === 'right' ? 'Right Drag → Menu' : 'Left Drag → ' + def.toUpperCase()) +
          '<div class="viz-drop-zone ' + (dropped ? 'ok' : 'active') + '">' +
            '<div class="demo-row-flex" style="font-size:11px;color:var(--text)">' + ico('folder', 12, 'var(--green)') + '<strong>Drop Target</strong><span class="mock-pill green" style="margin-left:auto">Border Glow</span></div>' +
            '<div class="muted" style="font-size:10px">' + esc(dstPath) + '</div>' +
            '<div class="demo-row-flex" style="gap:4px;margin-top:2px">' +
              '<span class="mc-chip">Canvas</span><span class="mc-chip">Dual Pane</span><span class="mc-chip">Sidebar</span><span class="mc-chip">Tab (600ms)</span><span class="mc-chip">Breadcrumb</span>' +
            '</div>' +
            (dropped && lastAction ? '<div class="mock-pill green" style="align-self:flex-start">' + ico(lastAction === 'Shortcut' ? 'link' : 'check', 11, 'var(--green)') + ' Executed: ' + esc(lastAction) + '</div>' : '') +
          '</div>' +
        '</div>' +
        (dropped && btn === 'right'
          ? '<div class="mock-menu" data-pin="1" style="margin-top:10px;max-width:290px">' +
              '<button class="mock-menu-item" data-pick="Copy here"><span>' + ico('copy', 12, 'var(--accent)') + ' ' + (def === 'copy' ? '<strong>Copy here (Default)</strong>' : 'Copy here') + '</span></button>' +
              '<button class="mock-menu-item" data-pick="Move here"><span>' + ico('arrowRight', 12, 'var(--amber)') + ' ' + (def === 'move' ? '<strong>Move here (Default)</strong>' : 'Move here') + '</span></button>' +
              '<button class="mock-menu-item" data-pick="Create shortcut (.lnk)"><span>' + ico('link', 12, 'var(--purple)') + ' Create shortcuts here (.lnk)</span></button>' +
              '<div class="mock-menu-sep"></div><button class="mock-menu-item" data-pick="Cancel"><span class="muted">Cancel</span></button>' +
            '</div>'
          : '') +
        '<div class="viz-callout-strip green">' + ico('check', 14, 'var(--green)') + '<span><strong>SHIPPED:</strong> Left/Right drag · Win32 SM_SWAPBUTTON · 1-frame-delayed bolded drop menu · <code>DragDropEffects.None</code> safe external return · NativeAOT <code>IShellLinkW</code> .lnk · <code>PlainDrag</code> UI · same-folder copy duplicate · edge auto-scroll &amp; <code>SysDragImage</code> sweep.</span></div>' +
        '<div class="viz-callout-strip amber" data-pin="3">' + ico('archive', 13, 'var(--amber)') + '<span><strong>Still Deferred:</strong> Archive virtual-stream drag-out (<code>CFSTR_FILEDESCRIPTORW</code>) &amp; relative PIDL <code>SHCreateDataObject</code> for 20k+ mixed external drags.</span></div>' +
      '</div>';
      el.innerHTML = winChrome('SharpExplorer — Drag & Drop (SHIPPED ✓)', dstPath, tb, body, 'OleInitialize + StaLane.Shell active ✓', 'Right-drag returns None (prevents Explorer delete)');
      el.querySelectorAll('[data-b]').forEach(function (b) { b.addEventListener('click', function () { btn = b.dataset.b; dropped = false; lastAction = null; render(); }); });
      el.querySelector('[data-plain]').addEventListener('change', function (e) { plainMode = e.target.value; dropped = false; render(); });
      el.querySelector('[data-src]').addEventListener('change', function (e) { src = e.target.value; dropped = false; render(); });
      el.querySelector('[data-drop]').addEventListener('click', function () { dropped = true; if (btn === 'left') { lastAction = def === 'move' ? 'Move here' : 'Copy here'; h.toast('Left-drop executed default: ' + lastAction); } render(); });
      el.querySelectorAll('[data-pick]').forEach(function (b) { b.addEventListener('click', function () { lastAction = b.dataset.pick; h.toast('Drop menu: ' + lastAction); dropped = (lastAction !== 'Cancel'); if (lastAction !== 'Cancel') btn = 'left'; render(); if (lastAction !== 'Cancel') btn = 'right'; }); });
      h.refreshPins();
    }
    render();
  };
})();
