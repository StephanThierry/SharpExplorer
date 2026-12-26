/* SharpExplorer Feature-Gap Interactive Visual Demos — Part 2 (Features 28–54) */
(function () {
  var D = window.SE_DEMOS;
  var V = window.SE_VIZ;
  function esc(s) {
    return String(s == null ? '' : s)
      .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
  }
  function ico(n, s, c) { return V ? V.ico(n, s, c) : ''; }
  function winChrome(t, p, tb, b, sl, sr) { return V ? V.winChrome(t, p, tb, b, sl, sr) : b; }
  function flow(st) { return V ? V.flow(st) : ''; }
  function compare(bt, bh, at, ah) { return V ? V.compare(bt, bh, at, ah) : bh + ah; }
  function fileRow(i, c, n, s, r, rc, ea) { return V ? V.fileRow(i, c, n, s, r, rc, ea) : n; }

  /* 28. ole-clipboard-virtual-files */
  D['ole-clipboard-virtual-files'] = function (el, f, h) {
    var mode = 'hdrop', imgFmt = 'PNG';
    function render() {
      var body = mode === 'hdrop'
        ? '<div class="mock-list" data-pin="1">' +
            fileRow('copy', 'var(--green)', 'CF_HDROP', 'Bi-directional paste between SharpExplorer & Windows Explorer', '<span class="mock-pill green">Interop</span>', 'ok-row') +
            fileRow('scissors', 'var(--amber)', 'Preferred DropEffect', 'DROPEFFECT_COPY (1) / DROPEFFECT_MOVE (2)') +
            fileRow('link', 'var(--accent)', 'Shell IDList Array (CIDA)', 'Enables native Explorer "Paste shortcut"') +
          '</div>'
        : mode === 'vfile'
          ? '<div class="mock-dialog" data-pin="2" style="padding:10px;box-shadow:none">' +
              flow([{ icon: 'cloud', title: 'Outlook / RDP', sub: 'IStream source' }, { icon: 'shield', tone: 'amber', title: 'Sanitize', sub: 'Zip-slip & CON/NUL' }, { icon: 'file', tone: 'green', title: '.rfpart Replace', sub: 'Atomic write' }]) +
              '<div class="demo-row-flex" style="margin-top:8px"><button class="mock-btn primary" data-sim>Stream Virtual File into Folder</button></div></div>'
          : '<div class="mock-dialog" data-pin="3" style="padding:10px;box-shadow:none">' +
              '<div class="demo-row-flex" style="margin-bottom:8px">' + ico('image', 15, 'var(--purple)') + '<strong>Paste Screenshot (CF_DIBV5 zero-alpha fix)</strong>' +
                ['PNG', 'JPEG', 'WebP'].map(function (fmt) { return '<button class="mock-btn' + (imgFmt === fmt ? ' active' : '') + '" data-fmt="' + fmt + '">' + fmt + '</button>'; }).join('') +
              '</div>' + fileRow('image', 'var(--purple)', 'paste-20261226-0915.' + imgFmt.toLowerCase(), 'Immediately opens InlineEditBox for renaming', '<span class="mock-pill accent">Text before image</span>') + '</div>';
      var tb = [['hdrop', 'Explorer CF_HDROP', 'copy'], ['vfile', 'Outlook Virtual Files', 'cloud'], ['img', 'Paste Image / Text', 'image']].map(function (m) {
        var p = m[0] === 'vfile' ? ' data-pin="2"' : m[0] === 'img' ? ' data-pin="3"' : '';
        return '<button class="mock-btn' + (mode === m[0] ? ' active' : '') + '"' + p + ' data-m="' + m[0] + '">' + ico(m[2], 12, 'currentColor') + ' ' + m[1] + '</button>';
      }).join('');
      el.innerHTML = winChrome('SharpExplorer — OLE Clipboard', 'Clipboard STA (10×15ms retry)', tb, '<div class="mock-main">' + body + '</div>', 'Replaces private in-memory _clipboard tuple', 'Format: ' + mode.toUpperCase());
      el.querySelectorAll('[data-m]').forEach(function (b) { b.addEventListener('click', function () { mode = b.dataset.m; render(); }); });
      el.querySelectorAll('[data-fmt]').forEach(function (b) { b.addEventListener('click', function () { imgFmt = b.dataset.fmt; render(); }); });
      var sm = el.querySelector('[data-sim]'); if (sm) sm.addEventListener('click', function () { h.toast('Streamed virtual file atomically via .rfpart'); });
      h.refreshPins();
    }
    render();
  };

  /* 29. rich-properties-acl-sigs */
  D['rich-properties-acl-sigs'] = function (el, f, h) {
    var tab = 'general', unblocked = false, aclWrite = true, verify = 'A94A8FE5', sampleHash = 'A94A8FE5';
    function render() {
      var body = '';
      if (tab === 'general') {
        body = '<div class="mock-list" data-pin="2">' +
          fileRow('zap', 'var(--accent)', 'sharp-setup.exe', '18.4 MB · Application · NTFS', '<span class="mock-pill green">NTFS</span>') +
          '<label class="mock-row" style="cursor:pointer;background:var(--surface2)"><input type="checkbox" data-unblk ' + (unblocked ? 'checked' : '') + ' />' + ico(unblocked ? 'check' : 'shield', 13, unblocked ? 'var(--green)' : 'var(--amber)') + '<span>' + (unblocked ? 'Unblocked (:Zone.Identifier removed)' : 'Security: Downloaded from Internet — <strong>Unblock</strong>') + '</span></label></div>';
      } else if (tab === 'security') {
        body = '<table class="ve-table" style="margin:0" data-pin="3"><tr><th>Principal</th><th>Read</th><th>Write</th><th>Full</th></tr><tr><td>MSI (Owner)</td><td>&#10003;</td><td><input type="checkbox" data-acl ' + (aclWrite ? 'checked' : '') + ' /></td><td>&#10003;</td></tr><tr><td>Administrators</td><td>&#10003;</td><td>&#10003;</td><td>&#10003;</td></tr></table>';
      } else if (tab === 'sig') {
        body = fileRow('shield', 'var(--green)', 'Valid Authenticode Signature', 'Signed by SharpExplorer Foundation (WinVerifyTrust OK)', '<span class="mock-pill green">Verified</span>', 'ok-row');
      } else {
        var match = verify.trim().toUpperCase() === sampleHash;
        body = '<div data-pin="4">' + fileRow('code', 'var(--accent)', 'CRC32: ' + sampleHash, 'Fast 256-entry lookup table ✓', '<button class="mock-btn" data-cp>Copy</button>') +
          '<div class="demo-row-flex" style="margin-top:8px"><input class="mock-input" data-v value="' + esc(verify) + '" placeholder="Paste hash to verify…" style="flex:1" /><span class="mock-pill ' + (match ? 'green' : 'red') + '">' + (match ? '&#10003; Match' : '&#10007; Mismatch') + '</span></div></div>';
      }
      el.innerHTML =
        '<div class="mock-dialog"><div class="demo-row-flex" data-pin="1" style="margin-bottom:10px">' +
          [['general', 'General'], ['security', 'Security (ACL)'], ['sig', 'Signatures'], ['hashes', 'Hashes']].map(function (t) {
            var p = t[0] === 'security' ? ' data-pin="3"' : t[0] === 'hashes' ? ' data-pin="4"' : '';
            return '<button class="mock-btn' + (tab === t[0] ? ' active' : '') + '"' + p + ' data-t="' + t[0] + '">' + t[1] + '</button>';
          }).join('') +
          '<div class="demo-spacer"></div><button class="mock-btn" data-nat>Windows Properties…</button></div>' + body + '</div>';
      el.querySelectorAll('[data-t]').forEach(function (b) { b.addEventListener('click', function () { tab = b.dataset.t; render(); }); });
      var u = el.querySelector('[data-unblk]'); if (u) u.addEventListener('change', function () { unblocked = u.checked; h.toast(unblocked ? 'Removed :Zone.Identifier sidecar' : 'Restored MOTW demo state'); render(); });
      var a = el.querySelector('[data-acl]'); if (a) a.addEventListener('change', function () { aclWrite = a.checked; });
      var vi = el.querySelector('[data-v]'); if (vi) vi.addEventListener('input', function () { verify = vi.value; render(); var n = el.querySelector('[data-v]'); n.focus(); n.setSelectionRange(verify.length, verify.length); });
      var cp = el.querySelector('[data-cp]'); if (cp) cp.addEventListener('click', function () { h.toast('Copied CRC32 hash'); });
      el.querySelector('[data-nat]').addEventListener('click', function () { h.toast('Calls SHObjectProperties on StaLane.Shell'); });
      h.refreshPins();
    }
    render();
  };

  /* 30. open-with-rules-share */
  D['open-with-rules-share'] = function (el, f, h) {
    var rules = ['VS Code', 'Typora', 'Notepad'];
    function render() {
      var body = '<div class="mock-main"><div class="demo-grid-2">' +
        '<div class="mock-dialog" data-pin="1" style="box-shadow:none">' + ico('code', 13, 'var(--accent)') + ' <strong>Open Rules for <code>.md</code> (app-local)</strong>' +
          '<div class="mock-list" style="margin:8px 0">' + rules.map(function (r, i) {
            return '<div class="mock-row"><span class="mock-badge">#' + (i + 1) + '</span><span style="flex:1">' + (i === 0 ? '<strong>' + r + ' (default)</strong>' : r) + '</span>' + (i > 0 ? '<button class="mock-btn" data-up="' + i + '">&uarr;</button>' : '') + '</div>';
          }).join('') + '</div><button class="mock-btn primary" data-launch>Double-Click README.md</button></div>' +
        '<div class="mock-dialog" data-pin="2" style="box-shadow:none">' + ico('globe', 13, 'var(--purple)') + ' <strong>Open With &amp; Share</strong>' +
          '<div class="mock-list" style="margin:8px 0">' +
            fileRow('zap', 'var(--accent)', 'SHAssocEnumHandlers', 'Off-UI TTL cached handlers', '<button class="mock-btn" data-ow>Query</button>') +
            fileRow('link', 'var(--purple)', 'Windows Share Sheet', 'WinRT IDataTransferManagerInterop', '<button class="mock-btn primary" data-pin="3" data-sh>Share</button>') +
          '</div></div></div></div>';
      el.innerHTML = winChrome('Open With & App-Local Rules', 'settings.json → OpenRules', '', body, 'Zero HKCU registry changes', 'Active #1: ' + rules[0]);
      el.querySelectorAll('[data-up]').forEach(function (b) { b.addEventListener('click', function () { var i = +b.dataset.up; var t = rules[i - 1]; rules[i - 1] = rules[i]; rules[i] = t; render(); }); });
      el.querySelector('[data-launch]').addEventListener('click', function () { h.toast('Launched README.md with ' + rules[0]); });
      el.querySelector('[data-ow]').addEventListener('click', function () { h.toast('Loaded handlers off-UI in 12 ms'); });
      el.querySelector('[data-sh]').addEventListener('click', function () { h.toast('Invoked WinRT IDataTransferManagerInterop Share UI'); });
      h.refreshPins();
    }
    render();
  };

  /* 31. safe-usb-eject-reconnect */
  D['safe-usb-eject-reconnect'] = function (el, f, h) {
    var ejected = false;
    function render() {
      var body = '<div class="mock-main">' +
        flow([{ icon: 'tabs', title: '1. Move Tabs', sub: '→ Home' }, { icon: 'eye', tone: 'amber', title: '2. Free Watcher', sub: 'Dispose handles' }, { icon: 'usb', tone: ejected ? 'green' : 'accent', title: '3. Eject DevNode', sub: ejected ? 'Safely stopped' : 'Ready' }]) +
        '<div class="viz-file-row' + (ejected ? ' cut' : '') + '" data-pin="1" style="margin-top:10px;border:1px solid var(--border);padding:10px">' +
          '<span class="viz-file-icon" style="color:' + (ejected ? 'var(--muted)' : 'var(--amber)') + '">' + ico('usb', 16, ejected ? 'var(--muted)' : 'var(--amber)') + '</span>' +
          '<div class="viz-file-meta"><div class="viz-file-name">E:\\ Samsung T7 (External SSD)</div><div class="viz-file-sub">' + (ejected ? 'Safely stopped — safe to unplug' : 'Mounted · 1 active tab watching E:\\Photos') + '</div></div>' +
          (ejected ? '<button class="mock-btn ok" data-pin="3" data-rec>Reconnect</button>' : '<button class="mock-btn danger" data-ej>&#9167; Eject Safely</button>') +
        '</div>' +
        '<div class="viz-callout-strip" data-pin="2">' + ico('shield', 13, 'var(--accent)') + '<span>Calls <code>CM_Request_Device_EjectW</code> after releasing own handles; reports exact <code>PNP_VETO_TYPE</code> on refusal.</span></div>' +
        '<div class="demo-note" data-pin="3">Stopped drives stay greyed-out with a one-click <strong>Reconnect</strong> button.</div>' +
      '</div>';
      el.innerHTML = winChrome('SharpExplorer — Safe USB Eject', 'E:\\', '', body, 'Hidden on C:\\ boot volume', ejected ? 'Stopped' : 'Mounted');
      var ej = el.querySelector('[data-ej]'); if (ej) ej.addEventListener('click', function () { ejected = true; h.toast('Released tab + watcher & ejected E:\\ cleanly'); render(); });
      var rc = el.querySelector('[data-rec]'); if (rc) rc.addEventListener('click', function () { ejected = false; h.toast('Re-enabled USB parent devnode'); render(); });
      h.refreshPins();
    }
    render();
  };

  /* 32. default-fm-cli-neighbours */
  D['default-fm-cli-neighbours'] = function (el, f, h) {
    var last = 'Waiting for launch command…';
    function render() {
      var tb = '<span data-pin="1" class="demo-row-flex" style="gap:5px">' + ['Win+E', '/select,report.pdf', 'shell:RecycleBinFolder'].map(function (cmd) {
        return '<button class="mock-btn" data-cmd="' + esc(cmd) + '">' + ico('terminal', 11, 'var(--accent)') + ' ' + esc(cmd) + '</button>';
      }).join('') + '</span>';
      var body = '<div class="mock-main">' +
        flow([{ icon: 'terminal', title: 'CLI / Win+E', sub: '/select, shell:' }, { icon: 'zap', tone: 'green', title: 'User-SID Pipe', sub: 'Single-instance' }, { icon: 'tabs', tone: 'purple', title: 'Open Tab', sub: 'Focuses window' }]) +
        '<div class="viz-callout-strip green" data-pin="2">' + ico('check', 13, 'var(--green)') + '<span>' + esc(last) + '</span></div>' +
        '<div class="demo-note" data-pin="3"><strong>Photos App Neighbours:</strong> Opening <code>02.jpg</code> sends sorted <code>NeighboringFilesQuery</code> <code>[01.jpg, 02.jpg, 03.jpg]</code> so Prev/Next follows SharpExplorer!</div>' +
      '</div>';
      el.innerHTML = winChrome('Single-Instance CLI & Default FM', 'HKCU\\Software\\Classes\\Directory', tb, body, 'Never touches HKLM · one-click Restore Explorer', 'Pipe v1');
      el.querySelectorAll('[data-cmd]').forEach(function (b) { b.addEventListener('click', function () { last = 'Forwarded "' + b.dataset.cmd + '" → existing window tab'; render(); }); });
      h.refreshPins();
    }
    render();
  };

  /* 33. open-save-dialog-elevation */
  D['open-save-dialog-elevation'] = function (el, f, h) {
    var pinned = 'D:\\dev\\SharpExplorer';
    function render() {
      var body = '<div class="mock-main">' +
        '<div class="mock-dialog" style="border-color:var(--accent);box-shadow:none">' +
          '<div class="demo-row-flex" style="margin-bottom:8px">' + ico('code', 15, 'var(--accent)') + '<strong>VS Code — Open File (via SharpExplorer Picker)</strong><span class="mock-pill accent" data-pin="3">COM Hook Active</span></div>' +
          '<div class="demo-row-flex" data-pin="1" style="margin-bottom:8px"><span class="muted">Open tabs:</span>' +
            ['D:\\dev\\SharpExplorer', 'D:\\dev\\rustyfiles', 'C:\\Users\\MSI\\Downloads'].map(function (p) {
              return '<button class="mock-btn' + (pinned === p ? ' active' : '') + '" data-p="' + esc(p) + '">' + ico('folder', 11, 'var(--folder)') + ' ' + esc(p.split('\\').pop()) + '</button>';
            }).join('') +
            '<button class="mock-btn primary" data-pin="2" data-pinapp>' + ico('bookmark', 11, 'currentColor') + ' Pin for code.exe</button>' +
          '</div>' +
          fileRow('shield', 'var(--green)', 'Fallback Guard Ready', 'Auto-yields to native comdlg32.dll if app adds custom controls') +
        '</div></div>';
      el.innerHTML = winChrome('SharpExplorer --pick <pipe>', pinned, '', body, 'InprocServer32 HKCU hook (optional)', 'code.exe');
      el.querySelectorAll('[data-p]').forEach(function (b) { b.addEventListener('click', function () { pinned = b.dataset.p; render(); }); });
      el.querySelector('[data-pinapp]').addEventListener('click', function () { h.toast('Pinned ' + pinned + ' as default Open dialog folder for code.exe'); });
      h.refreshPins();
    }
    render();
  };

  /* 34. multi-format-archive-vfs */
  D['multi-format-archive-vfs'] = function (el, f, h) {
    var crumbs = ['Downloads'];
    var map = { Downloads: ['release.7z.001', 'ubuntu.iso', 'backup.tar.zst', 'assets.rar'], 'release.7z.001': ['bin', 'README.md'], bin: ['app.exe', 'native.dll'], 'ubuntu.iso': ['casper', 'boot'], 'backup.tar.zst': ['src', 'Cargo.toml'], 'assets.rar': ['sprites', 'audio'] };
    function render() {
      var cur = crumbs[crumbs.length - 1], items = map[cur] || ['(extracted to temp preview cache)'];
      var tb = '<span data-pin="1" class="demo-row-flex" style="gap:4px">' + crumbs.map(function (c, i) { return '<button class="mock-btn' + (i === crumbs.length - 1 ? ' active' : '') + '" data-ci="' + i + '">' + ico(i === 0 ? 'folder' : 'archive', 11, i === 0 ? 'var(--folder)' : 'var(--amber)') + ' ' + esc(c) + '</button>'; }).join(' <span class="muted">&rsaquo;</span> ') + '</span>';
      var body = '<div class="mock-main"><div class="mock-list" data-pin="2">' + items.map(function (it) {
        var dir = !!map[it];
        return '<div class="viz-file-row" data-in="' + esc(it) + '" style="cursor:pointer">' +
          '<span class="viz-file-icon" style="color:' + (dir ? 'var(--amber)' : 'var(--accent)') + '">' + ico(dir ? 'archive' : 'file', 14, dir ? 'var(--amber)' : 'var(--accent)') + '</span>' +
          '<div class="viz-file-meta"><div class="viz-file-name">' + esc(it) + '</div><div class="viz-file-sub">' + (dir ? 'Click to drill into virtual folder' : 'Extracts to 64 MiB bounded temp cache') + '</div></div>' +
          '<span class="mock-pill">' + (dir ? 'Browse VFS' : 'Extract') + '</span></div>';
      }).join('') + '</div>' +
      '<div class="viz-callout-strip green" data-pin="3">' + ico('check', 13, 'var(--green)') + '<span><strong>FIXED:</strong> <code>TabState.ArchivePath/ArchiveInnerDir</code>, <code>ExtractEntryToTemp</code> (64 MiB cap), &amp; clear <code>NotSupportedException</code> for .7z/.rar/.iso (decoders pending).</span></div></div>';
      el.innerHTML = winChrome('SharpExplorer — Archive VFS', crumbs.join(' :: '), tb, body, 'Click archive rows to browse', 'ZIP/TAR live · 7z/RAR/ISO planned');
      el.querySelectorAll('[data-ci]').forEach(function (b) { b.addEventListener('click', function () { crumbs = crumbs.slice(0, +b.dataset.ci + 1); render(); }); });
      el.querySelectorAll('[data-in]').forEach(function (r) { r.addEventListener('click', function () { var n = r.dataset.in; if (map[n]) { crumbs.push(n); render(); } else h.toast('Extracted ' + n + ' safely to bounded temp cache'); }); });
      h.refreshPins();
    }
    render();
  };

  /* 35. archive-create-edit-extract-ui */
  D['archive-create-edit-extract-ui'] = function (el, f, h) {
    var fmt = '7z', split = 'None', roots = 'multi';
    function render() {
      var target = roots === 'single' ? 'C:\\Downloads\\project\\ (1 root folder — flat extract!)' : 'C:\\Downloads\\archive-name\\ (wrapped to prevent clutter!)';
      var body = '<div class="mock-main"><div class="demo-grid-2">' +
        '<div class="mock-dialog" data-pin="1" style="box-shadow:none">' + ico('archive', 13, 'var(--amber)') + ' <strong>Create Archive</strong>' +
          '<div class="demo-row-flex" style="margin:8px 0">' + ['ZIP', '7z', 'TAR.ZST'].map(function (x) { return '<button class="mock-btn' + (fmt === x ? ' active' : '') + '" data-fmt="' + x + '">' + x + '</button>'; }).join('') + '</div>' +
          '<div class="demo-row-flex"><input class="mock-input" type="password" placeholder="AES-256 Password (session)" style="flex:1" /><select class="select-sm" style="max-width:110px" data-sp><option' + (split === 'None' ? ' selected' : '') + '>No split</option><option' + (split === '100 MB' ? ' selected' : '') + '>100 MB</option><option' + (split === '4 GB' ? ' selected' : '') + '>4 GB FAT32</option></select></div>' +
          '<button class="mock-btn primary" style="margin-top:8px" data-go>Compress via Queue</button></div>' +
        '<div class="mock-dialog" data-pin="2" style="box-shadow:none">' + ico('zap', 13, 'var(--green)') + ' <strong>Smart Extract Simulator</strong>' +
          '<div class="demo-row-flex" style="margin:8px 0"><button class="mock-btn' + (roots === 'multi' ? ' active' : '') + '" data-r="multi">100 loose files</button><button class="mock-btn' + (roots === 'single' ? ' active' : '') + '" data-r="single">1 root folder</button></div>' +
          '<div class="viz-callout-strip green" data-pin="3" style="margin-top:0">' + ico('folder', 13, 'var(--green)') + '<span>' + esc(target) + '</span></div></div></div></div>';
      el.innerHTML = winChrome('SharpExplorer — Archive Tools', 'ArchiveBrowser', '', body, 'Reserved device names sanitized ✓', 'Format: ' + fmt);
      el.querySelectorAll('[data-fmt]').forEach(function (b) { b.addEventListener('click', function () { fmt = b.dataset.fmt; render(); }); });
      el.querySelector('[data-sp]').addEventListener('change', function (e) { split = e.target.value; });
      el.querySelectorAll('[data-r]').forEach(function (b) { b.addEventListener('click', function () { roots = b.dataset.r; render(); }); });
      el.querySelector('[data-go]').addEventListener('click', function () { h.toast('Queued ' + fmt + ' archive creation (' + split + ')'); });
      h.refreshPins();
    }
    render();
  };

  /* 36. rich-quick-preview-wide-dock */
  D['rich-quick-preview-wide-dock'] = function (el, f, h) {
    var file = 'code', dock = 'right';
    var samples = {
      code: '<pre style="margin:0;font-family:var(--font-mono);font-size:11px"><span style="color:#c084fc">public readonly struct</span> <span style="color:#60a5fa">Entry</span>\n{\n    <span style="color:#c084fc">public readonly int</span> NameOffset;\n    <span style="color:#34d399">// Zero heap refs in hot array</span>\n}</pre>',
      audio: '<div class="demo-row-flex">' + ico('audio', 14, 'var(--accent)') + '<strong>track.mp3 · 03:42</strong><span class="mock-pill accent">Synced .lrc</span></div><svg viewBox="0 0 260 40" width="100%" height="40" style="margin:6px 0">' + Array.from({ length: 32 }, function (_, i) { var hh = 8 + Math.round(Math.abs(Math.sin(i * 0.55)) * 28); return '<rect x="' + (i * 8) + '" y="' + (20 - hh / 2) + '" width="5" height="' + hh + '" rx="2" fill="' + (i < 13 ? '#60a5fa' : '#39465c') + '"/>'; }).join('') + '</svg><div class="muted">&#9835; [01:12] Sailing through 100,000 files…</div>',
      diff: '<div style="font-family:var(--font-mono);font-size:11px"><div class="mock-row danger-row">- Thread.Sleep(150); // UI block</div><div class="mock-row ok-row">+ await Task.Run(..., ct); // non-blocking</div></div>',
      hex: '<pre style="margin:0;font-family:var(--font-mono);font-size:11px;color:var(--muted)">00000000  4D 5A 90 00 03 00 00 00  MZ......\n00000008  04 00 00 00 FF FF 00 00  ........</pre>',
      pdf: fileRow('file', 'var(--red)', 'report.pdf', 'WinRT Windows.Data.Pdf · Page 1 / 12 (password & zoom ready)', '<span class="mock-pill green">Multi-page</span>', 'ok-row')
    };
    function render() {
      var layout = dock === 'bottom' ? 'display:flex;flex-direction:column;gap:8px' : 'display:grid;grid-template-columns:180px 1fr;gap:8px';
      var tb = '<span data-pin="2" class="demo-row-flex" style="gap:4px">' + [['code', 'app.cs'], ['audio', 'track.mp3'], ['diff', 'v1↔v2'], ['hex', 'kernel.bin'], ['pdf', 'report.pdf']].map(function (s) {
        return '<button class="mock-btn' + (file === s[0] ? ' active' : '') + '" data-s="' + s[0] + '">' + s[1] + '</button>';
      }).join('') + '</span><div class="demo-spacer"></div><button class="mock-btn" data-pin="3" data-dock>Dock: ' + (dock === 'right' ? 'Right' : 'Bottom Wide') + '</button>';
      var body = '<div class="mock-main" style="' + layout + '">' +
        '<div class="mock-dialog" style="padding:8px;box-shadow:none">' + fileRow('folder', 'var(--folder)', 'File List', 'Arrow keys step live') + '</div>' +
        '<div class="mock-dialog" data-pin="1" style="padding:10px;box-shadow:none">' + samples[file] + '</div></div>';
      el.innerHTML = winChrome('SharpExplorer — Rich Quick Preview (Space)', 'D:\\Preview', tb, body, 'ToggleQuickPreview respects _secondaryActive ✓', 'Dock: ' + dock);
      el.querySelectorAll('[data-s]').forEach(function (b) { b.addEventListener('click', function () { file = b.dataset.s; render(); }); });
      el.querySelector('[data-dock]').addEventListener('click', function () { dock = dock === 'right' ? 'bottom' : 'right'; render(); });
      h.refreshPins();
    }
    render();
  };

  /* 37. two-tier-gpu-thumb-cache */
  D['two-tier-gpu-thumb-cache'] = function (el, f, h) {
    var pick = 'jpg';
    var info = {
      jpg: { t: 0, tier: 'Tier 1: Unmanaged GPU LRU', ms: '0.08 ms', src: 'SKBitmap LRU (0 B GC)' },
      svg: { t: 1, tier: 'Tier 2: FNV-1a Disk Cache', ms: '1.1 ms', src: 'Verified WebP/JPEG q85' },
      pdf: { t: 2, tier: 'Tier 3: IShellItemImageFactory', ms: '19 ms', src: 'Native Windows Shell thumb' },
      cr3: { t: 2, tier: 'Tier 3: IShellItemImageFactory', ms: '28 ms', src: 'RAW Codec (no hydration)' }
    };
    function render() {
      var cur = info[pick];
      var tb = [['jpg', 'photo.jpg', 'image'], ['svg', 'icon.svg', 'code'], ['pdf', 'doc.pdf', 'file'], ['cr3', 'raw.cr3', 'image']].map(function (x) {
        return '<button class="mock-btn' + (pick === x[0] ? ' active' : '') + '" data-p="' + x[0] + '">' + ico(x[2], 12, 'currentColor') + ' ' + x[1] + '</button>';
      }).join('');
      var body = '<div class="mock-main">' +
        '<div data-pin="1">' + flow([
          { icon: 'zap', tone: cur.t === 0 ? 'green' : '', title: 'Tier 1: GPU LRU', sub: '0.08 ms' },
          { icon: 'drive', tone: cur.t === 1 ? 'green' : '', title: 'Tier 2: FNV-1a Disk', sub: '1.1 ms' },
          { icon: 'shield', tone: cur.t === 2 ? 'amber' : '', title: 'Tier 3: Shell / Skia', sub: '19–28 ms' }
        ]) + '</div>' +
        '<div class="demo-row-flex" style="margin-top:8px"><span class="mock-pill green">' + cur.tier + '</span><span class="mock-pill accent">' + cur.ms + '</span><span class="mock-pill" data-pin="2">' + cur.src + '</span></div>' +
        '<div class="demo-note" data-pin="3">16-byte binary header stores magic + dims + 64-bit FNV-1a checksum with automatic 512 MB / 30-day eviction.</div></div>';
      el.innerHTML = winChrome('Thumbnail Cache Pipeline', '%LocalAppData%\\SharpExplorer\\thumbs', tb, body, 'Zero-alloc Span ComputeKey', cur.ms);
      el.querySelectorAll('[data-p]').forEach(function (b) { b.addEventListener('click', function () { pick = b.dataset.p; render(); }); });
      h.refreshPins();
    }
    render();
  };

  /* 38. treemap-duplicate-finder */
  D['treemap-duplicate-finder'] = function (el, f, h) {
    var tab = 'treemap', zoom = null;
    var blocks = [
      { n: 'Videos', sz: 48, c: '#3b82f6', kids: [{ n: 'demo-4k.mp4', sz: 31 }, { n: 'capture.mkv', sz: 17 }] },
      { n: 'Builds', sz: 29, c: '#8b5cf6', kids: [{ n: 'win-x64', sz: 20 }, { n: 'obj', sz: 9 }] },
      { n: 'Photos', sz: 16, c: '#10b981', kids: [{ n: 'RAW', sz: 11 }, { n: 'JPG', sz: 5 }] },
      { n: 'Docs', sz: 7, c: '#f59e0b', kids: [{ n: 'PDF', sz: 7 }] }
    ];
    function render() {
      var list = zoom ? zoom.kids : blocks;
      var tb = '<span data-pin="1" class="demo-row-flex" style="gap:4px"><button class="mock-btn' + (tab === 'treemap' ? ' active' : '') + '" data-t="treemap">Squarified Treemap</button>' +
        '<button class="mock-btn' + (tab === 'dupes' ? ' active' : '') + '" data-pin="3" data-t="dupes">Duplicates (2 groups)</button></span>' +
        (zoom && tab === 'treemap' ? '<button class="mock-btn" data-up>&larr; Up from ' + esc(zoom.n) + '</button>' : '');
      var body = '<div class="mock-main">' +
        (tab === 'treemap'
          ? '<div data-pin="2" style="display:flex;gap:4px;height:132px">' + list.map(function (b, i) {
              return '<button data-b="' + i + '" style="flex:' + b.sz + ';border:1px solid rgba(255,255,255,.22);border-radius:7px;background:' + (b.c || zoom.c) + ';color:#fff;cursor:pointer;display:flex;flex-direction:column;justify-content:center;align-items:center;font-weight:700;padding:4px"><span>' + esc(b.n) + '</span><span style="font-size:10.5px;opacity:.85">' + b.sz + ' GB</span></button>';
            }).join('') + '</div>'
          : '<div data-pin="3" class="mock-list">' +
              fileRow('shield', 'var(--green)', 'backup.iso (Keep newest · 4.2 GB)', 'SHA-256 matched · protected', '<span class="mock-pill green">Protected</span>', 'ok-row') +
              fileRow('trash', 'var(--red)', 'backup-copy.iso (Older · 4.2 GB)', 'Re-verified before Recycle Bin', '<span class="mock-pill red">Recycle</span>', 'danger-row') +
            '</div>') + '</div>';
      el.innerHTML = winChrome('FolderSizeWindow — Treemap & Duplicates', 'D:\\', tb, body, 'Single scanned tree powers all 3 tabs', zoom ? 'Drilled: ' + zoom.n : 'Root');
      el.querySelectorAll('[data-t]').forEach(function (b) { b.addEventListener('click', function () { tab = b.dataset.t; render(); }); });
      var up = el.querySelector('[data-up]'); if (up) up.addEventListener('click', function () { zoom = null; render(); });
      el.querySelectorAll('[data-b]').forEach(function (b) { b.addEventListener('click', function () { if (!zoom) { zoom = blocks[+b.dataset.b]; render(); } else h.toast('Selected leaf: ' + zoom.kids[+b.dataset.b].n); }); });
      h.refreshPins();
    }
    render();
  };

  /* 39. ftp-sftp-remote-fs */
  D['ftp-sftp-remote-fs'] = function (el, f, h) {
    var trusted = false;
    function render() {
      var tb = '<span data-pin="1" class="demo-row-flex" style="flex:1;gap:6px">' + ico('globe', 13, 'var(--accent)') + '<input class="mock-input" value="sftp://deploy@nas.local/srv/releases" style="flex:1" /><span class="mock-pill ' + (trusted ? 'green' : 'amber') + '">' + (trusted ? ico('lock', 10, 'var(--green)') + ' Connected' : 'Verify Host Key') + '</span></span>';
      var body = '<div class="mock-main">' +
        flow([{ icon: 'globe', title: 'sftp:// URI', sub: 'NormalizePath fixed ✓' }, { icon: 'shield', tone: trusted ? 'green' : 'amber', title: 'known_hosts', sub: 'SHA-256 ED25519' }, { icon: 'cloud', tone: 'purple', title: 'Remote Tab', sub: 'Queued transfers' }]) +
        (!trusted
          ? '<div class="mock-dialog" data-pin="2" style="margin-top:8px;box-shadow:none"><strong>Unknown SSH Host Key (ED25519)</strong><div class="muted" style="margin:5px 0"><code>SHA256:8xK3mP2vQ9L1rT5nB7wZ4cY6eH0jF2dG</code></div><button class="mock-btn ok" data-trust>Trust &amp; Save to known_hosts</button></div><div class="demo-note" data-pin="3">Uploads/downloads flow through Status Center queue with same-server move.</div>'
          : '<div class="mock-list" style="margin-top:8px" data-pin="3">' + fileRow('folder', 'var(--folder)', 'v1.0.0', 'drwxr-xr-x') + fileRow('archive', 'var(--amber)', 'SharpExplorer-win-x64.zip', '24.8 MB') + '</div>') +
      '</div>';
      el.innerHTML = winChrome('SharpExplorer — Remote SFTP/FTP', 'sftp://nas.local/srv/releases', tb, body, 'URI slash preservation FIXED ✓', trusted ? 'Trusted' : 'Unverified');
      var tr = el.querySelector('[data-trust]'); if (tr) tr.addEventListener('click', function () { trusted = true; h.toast('Saved fingerprint to ~/.ssh/known_hosts'); render(); });
      h.refreshPins();
    }
    render();
  };

  /* 40. tags-aliases-ui-persistence */
  D['tags-aliases-ui-persistence'] = function (el, f, h) {
    var q = 'tag:Urgent AND NOT Done';
    var items = [
      { n: 'contract-final.pdf', tags: ['Urgent', 'Review'] },
      { n: 'invoice-old.pdf', tags: ['Urgent', 'Done'] },
      { n: 'roadmap.md', tags: ['Review'] }
    ];
    var colors = { Urgent: '#f87171', Review: '#fbbf24', Done: '#34d399' };
    function match(it) { return (q.indexOf('Urgent') >= 0 && q.indexOf('NOT Done') >= 0) ? it.tags.indexOf('Urgent') >= 0 && it.tags.indexOf('Done') < 0 : true; }
    function render() {
      var tb = ico('tag', 13, 'var(--accent)') + '<input class="mock-input" data-pin="2" data-q value="' + esc(q) + '" style="flex:1" /><button class="mock-btn" data-pin="3" data-al>@docs &rarr; C:\\Docs</button>';
      var body = '<div class="mock-main mock-list">' + items.map(function (it, i) {
        var ok = match(it);
        return '<div class="mock-row' + (ok ? ' selected' : ' cut') + '" data-pin="' + (i === 0 ? '1' : '') + '">' + ico('file', 13, ok ? 'var(--accent)' : 'var(--muted)') + '<span style="flex:1">' + esc(it.n) + '</span>' +
          Object.keys(colors).map(function (tg) {
            var on = it.tags.indexOf(tg) >= 0;
            return '<button class="mock-btn" data-i="' + i + '" data-tg="' + tg + '" style="padding:1px 7px;' + (on ? 'border-color:' + colors[tg] : 'opacity:.45') + '"><span style="color:' + colors[tg] + '">&#9679;</span> ' + tg + '</button>';
          }).join('') + '</div>';
      }).join('') + '</div>';
      el.innerHTML = winChrome('SharpExplorer — Tags & @Aliases', 'D:\\Work', tb, body, 'FollowMoveOrRename descendant rewrite wired ✓', 'tags.json pending');
      el.querySelectorAll('[data-tg]').forEach(function (b) { b.addEventListener('click', function () { var arr = items[+b.dataset.i].tags, idx = arr.indexOf(b.dataset.tg); if (idx >= 0) arr.splice(idx, 1); else arr.push(b.dataset.tg); render(); }); });
      el.querySelector('[data-q]').addEventListener('input', function (e) { q = e.target.value; render(); });
      el.querySelector('[data-al]').addEventListener('click', function () { h.toast('Resolved @docs → C:\\Users\\MSI\\Documents'); });
      h.refreshPins();
    }
    render();
  };

  /* 41. in-app-speed-test */
  D['in-app-speed-test'] = function (el, f, h) {
    var running = false, p1 = 100, p2 = 100;
    function render() {
      var tb = '<span data-pin="2" class="demo-row-flex" style="gap:6px">' + ico('zap', 13, 'var(--green)') + '<strong>Listing 100k Files</strong></span><div class="demo-spacer"></div><button class="mock-btn primary" data-run>Run Live Race</button><button class="mock-btn" data-pin="3" data-cp>Copy Markdown</button>';
      var body = '<div class="mock-main" data-pin="1">' +
        '<div style="margin-bottom:8px"><div class="demo-row-flex"><strong>SharpExplorer (.NET 10)</strong><span class="mock-pill green">~120 ms target</span></div><div class="mock-progress green" style="margin-top:4px"><span style="width:' + p1 + '%"></span></div></div>' +
        '<div style="margin-bottom:8px"><div class="demo-row-flex"><strong>rustyfiles (Rust)</strong><span class="mock-pill accent">101 ms</span></div><div class="mock-progress" style="margin-top:4px"><span style="width:' + p1 + '%"></span></div></div>' +
        '<div><div class="demo-row-flex"><strong>Windows File Explorer</strong><span class="mock-pill red">1,148 ms</span></div><div class="mock-progress red" style="margin-top:4px"><span style="width:' + p2 + '%"></span></div></div></div>';
      el.innerHTML = winChrome('Settings → Speed Test', 'Temp Benchmark Fixture', tb, body, 'Always cleans up temp directory in finally', 'Median of 3');
      el.querySelector('[data-run]').addEventListener('click', function () {
        if (running) return; running = true; p1 = 0; p2 = 0; render();
        var t = setInterval(function () { p1 = Math.min(100, p1 + 16); p2 = Math.min(100, p2 + 3.2); var bars = el.querySelectorAll('.mock-progress > span'); if (bars[0]) bars[0].style.width = p1 + '%'; if (bars[1]) bars[1].style.width = p1 + '%'; if (bars[2]) bars[2].style.width = p2 + '%'; if (p2 >= 100) { clearInterval(t); running = false; h.toast('Race complete!'); } }, 45);
      });
      el.querySelector('[data-cp]').addEventListener('click', function () { h.toast('Copied benchmark Markdown table'); });
      h.refreshPins();
    }
    render();
  };

  /* 42. settings-hub-search-merge */
  D['settings-hub-search-merge'] = function (el, f, h) {
    var q = '';
    var rows = [
      { i: 'trash', cat: 'Files', label: 'Fast NTFS Recycle Bin (FastRecycle)' },
      { i: 'shield', cat: 'Operations', label: 'Post-copy verify mode (CopyVerify)' },
      { i: 'mouseRight', cat: 'Operations', label: 'Plain left-drag mode (PlainDrag — wired ✓)' },
      { i: 'tabs', cat: 'Tabs', label: 'Restore last session on startup' }
    ];
    function render() {
      var hit = q.trim() ? rows.findIndex(function (r) { return r.label.toLowerCase().indexOf(q.toLowerCase()) >= 0; }) : -1;
      var body = '<div class="mock-body">' +
        '<div class="mock-sidebar" data-pin="1" style="width:180px">' +
          '<input class="mock-input" data-q value="' + esc(q) + '" placeholder="Search (e.g. verify)…" style="width:100%;margin-bottom:6px" />' +
          ['General', 'Appearance', 'Tabs', 'Files', 'Operations', 'Advanced'].map(function (c) { return '<div class="mock-row" style="font-size:11.5px">' + ico('sliders', 11, 'var(--muted)') + ' ' + c + '</div>'; }).join('') +
        '</div>' +
        '<div class="mock-main mock-list">' +
          rows.map(function (r, i) { return fileRow(r.i, 'var(--accent)', r.label, 'Category: ' + r.cat, '<span class="mock-pill">' + r.cat + '</span>', i === hit ? 'pulse-hl' : '', i === 0 ? ' data-pin="2"' : ''); }).join('') +
          '<div class="demo-row-flex" data-pin="3" style="margin-top:8px"><button class="mock-btn" data-exp>Export JSON</button><button class="mock-btn" data-rst>Reset Page</button><span class="muted">3-way merge protects concurrent windows</span></div>' +
        '</div></div>';
      el.innerHTML = winChrome('Settings Hub', 'settings.json (ShowFolderSizeColumns session-only by design)', '', body, 'PlainDrag now exposed in Settings UI ✓', 'Type to pulse-highlight');
      var inp = el.querySelector('[data-q]'); inp.addEventListener('input', function () { q = inp.value; render(); var n = el.querySelector('[data-q]'); n.focus(); n.setSelectionRange(q.length, q.length); });
      el.querySelector('[data-exp]').addEventListener('click', function () { h.toast('Exported portable settings (private history stripped)'); });
      el.querySelector('[data-rst]').addEventListener('click', function () { h.toast('Reset current category only'); });
      h.refreshPins();
    }
    render();
  };

  /* 43. keymap-toolbar-quick-commands */
  D['keymap-toolbar-quick-commands'] = function (el, f, h) {
    var rec = null;
    var binds = [{ id: 'New Tab', key: 'Ctrl+T' }, { id: 'Close Tab', key: 'Ctrl+W' }, { id: 'Redo', key: 'Ctrl+Y' }];
    var tbItems = [{ id: 'Back', on: true }, { id: 'Dual Pane', on: true }, { id: 'Preview', on: true }, { id: 'code {folder}', on: true }];
    function render() {
      var body = '<div class="mock-main"><div class="demo-grid-2">' +
        '<div class="mock-dialog" data-pin="1" style="box-shadow:none">' + ico('sliders', 13, 'var(--accent)') + ' <strong>Live Keymap Editor</strong>' +
          '<div class="mock-list" style="margin-top:8px">' + binds.map(function (b, i) {
            return '<div class="mock-row"><span style="flex:1">' + b.id + '</span><button class="mock-btn' + (rec === i ? ' active' : '') + '" data-rec="' + i + '">' + (rec === i ? 'Press key…' : b.key) + '</button></div>';
          }).join('') + '</div></div>' +
        '<div class="mock-dialog" data-pin="2" style="box-shadow:none">' + ico('terminal', 13, 'var(--purple)') + ' <strong>Toolbar &amp; Quick Commands</strong>' +
          '<div class="demo-row-flex" style="margin-top:8px">' + tbItems.map(function (t, i) {
            return '<button class="mock-btn' + (t.on ? ' active' : '') + '" ' + (i === 3 ? 'data-pin="3"' : '') + ' data-tb="' + i + '">' + (t.on ? '&#10003; ' : '') + esc(t.id) + '</button>';
          }).join('') + '</div></div></div></div>';
      el.innerHTML = winChrome('Keymap & Toolbar Customizer', 'keymap.json', '', body, 'Click any key pill to record live', 'Auto !Input guard');
      el.querySelectorAll('[data-rec]').forEach(function (b) { b.addEventListener('click', function () { rec = +b.dataset.rec; render(); }); });
      el.querySelectorAll('[data-tb]').forEach(function (b) { b.addEventListener('click', function () { var i = +b.dataset.tb; tbItems[i].on = !tbItems[i].on; render(); }); });
      if (rec !== null) {
        var onKey = function (e) {
          if (['Control', 'Shift', 'Alt', 'Meta'].indexOf(e.key) >= 0) return;
          e.preventDefault();
          var combo = (e.ctrlKey ? 'Ctrl+' : '') + (e.shiftKey ? 'Shift+' : '') + (e.altKey ? 'Alt+' : '') + e.key.toUpperCase();
          binds[rec].key = combo; rec = null; document.removeEventListener('keydown', onKey); h.toast('Rebound to ' + combo); render();
        };
        document.addEventListener('keydown', onKey, { once: true });
      }
      h.refreshPins();
    }
    render();
  };

  /* 44. i18n-rtl-themes-true-mica */
  D['i18n-rtl-themes-true-mica'] = function (el, f, h) {
    var backdrop = 'mica', rtl = false, scale = 100, loc = 'EN';
    var labels = { EN: 'Documents', DE: 'Dokumente', JA: 'ドキュメント', AR: 'المستندات' };
    function render() {
      var bgStyle = backdrop === 'opaque' ? 'background:#141a24;' : backdrop === 'oled' ? 'background:#000;' : backdrop === 'mica' ? 'background:rgba(20,26,36,0.72);backdrop-filter:blur(18px);' : 'background:rgba(20,26,36,0.48);backdrop-filter:blur(26px);';
      el.innerHTML =
        '<div style="border-radius:10px;padding:14px;background:linear-gradient(135deg,#1e3a8a 0%,#7c3aed 48%,#0ea5e9 100%)" data-pin="1">' +
          '<div style="' + bgStyle + 'border:1px solid rgba(255,255,255,.2);border-radius:10px;padding:12px;color:#fff;font-size:' + (12 * scale / 100) + 'px">' +
            '<div class="demo-row-flex" style="margin-bottom:10px">' +
              ['opaque', 'mica', 'acrylic', 'oled'].map(function (b) { return '<button class="mock-btn' + (backdrop === b ? ' active' : '') + '" data-b="' + b + '">' + b + '</button>'; }).join('') +
              '<button class="mock-btn' + (rtl ? ' active' : '') + '" data-pin="2" data-rtl>RTL Bidi</button>' +
              '<select class="select-sm" data-pin="3" style="max-width:74px" data-loc>' + Object.keys(labels).map(function (k) { return '<option' + (loc === k ? ' selected' : '') + '>' + k + '</option>'; }).join('') + '</select>' +
              '<label style="font-size:11px">' + scale + '% <input type="range" min="85" max="125" step="5" value="' + scale + '" data-sc style="width:70px" /></label>' +
            '</div>' +
            '<div dir="' + (rtl ? 'rtl' : 'ltr') + '" style="display:flex;align-items:center;gap:8px">' + ico('folder', 16, '#fbbf24') + '<strong>' + labels[loc] + '</strong> — <span>' + (rtl ? 'تقرير_المشروع_2026.pdf' : 'project_report_2026.pdf') + '</span></div>' +
          '</div></div>';
      el.querySelectorAll('[data-b]').forEach(function (b) { b.addEventListener('click', function () { backdrop = b.dataset.b; render(); }); });
      el.querySelector('[data-rtl]').addEventListener('click', function () { rtl = !rtl; render(); });
      el.querySelector('[data-loc]').addEventListener('change', function (e) { loc = e.target.value; rtl = loc === 'AR'; render(); });
      el.querySelector('[data-sc]').addEventListener('input', function (e) { scale = +e.target.value; render(); });
      h.refreshPins();
    }
    render();
  };

  /* 45. real-incremental-watcher */
  D['real-incremental-watcher'] = function (el, f, h) {
    var count = 0, mode = 'Idle — waiting for filesystem changes', rows = ['alpha.txt', 'beta.txt', 'gamma.txt'];
    function render() {
      var tb = '<button class="mock-btn primary" data-ev="1">+1 Event</button><button class="mock-btn" data-ev="15">+15 Events</button><button class="mock-btn danger" data-ev="300">+300 Burst (&gt;256)</button><div class="demo-spacer"></div><span class="mock-pill ' + (count > 256 ? 'red' : 'green') + '" data-pin="1">' + count + ' / 256</span>';
      var body = '<div class="mock-main">' +
        flow([{ icon: 'zap', title: 'FSW Event', sub: 'Off-thread setup ✓' }, { icon: 'sliders', tone: count > 256 ? 'red' : 'amber', title: 'Coalesce', sub: count + ' / 256' }, { icon: count > 256 ? 'alert' : 'check', tone: count > 256 ? 'red' : 'green', title: count > 256 ? 'Full Rescan' : 'Binary Patch', sub: 'Keep scroll/sel' }]) +
        '<div class="viz-callout-strip ' + (count > 256 ? 'amber' : 'green') + '" data-pin="3">' + ico(count > 256 ? 'alert' : 'check', 13, count > 256 ? 'var(--amber)' : 'var(--green)') + '<span><strong>Action:</strong> ' + esc(mode) + '</span></div>' +
        '<div class="mock-list" data-pin="2" style="margin-top:6px">' + rows.map(function (r, i) { return fileRow('file', 'var(--accent)', r, i === 1 ? 'Selection preserved in-place!' : 'Untouched row', i === 1 ? '<span class="mock-pill accent">Selected</span>' : '', i === 1 ? 'selected' : ''); }).join('') + '</div></div>';
      el.innerHTML = winChrome('IncrementalWatcher', '\\\\?\\UNC\\server\\share (fixed ✓)', tb, body, 'ToWatchPath & off-thread creation fixed ✓', 'Pending: Catalog.PatchEntries');
      el.querySelectorAll('[data-ev]').forEach(function (b) {
        b.addEventListener('click', function () {
          count = +b.dataset.ev;
          if (count > 256) mode = 'MAX_NAMES=256 exceeded → Full async rescan fallback';
          else { mode = 'Binary-search patched ' + count + ' entry/entries in-place (0 full reload!)'; rows.push('new_' + count + '.log'); if (rows.length > 5) rows.shift(); }
          render();
        });
      });
      h.refreshPins();
    }
    render();
  };

  /* 46. posix-parity-uia-state-api */
  D['posix-parity-uia-state-api'] = function (el, f, h) {
    var os = 'win', showJson = false;
    var matrix = {
      win: [['drive', 'FindFirstFileExW'], ['trash', 'NTFS $R/$I v2'], ['zap', 'ReadDirectoryChangesW'], ['shield', 'IFileOperation + STA']],
      mac: [['drive', 'opendir / readdir'], ['trash', 'NSFileManager.trashItemAtURL'], ['zap', 'FSEvents'], ['shield', 'AppKit / Icon Services']],
      linux: [['drive', 'readdir / statvfs'], ['trash', 'XDG .trashinfo (wired)'], ['zap', 'inotify'], ['shield', 'GIO / xdg-open']]
    };
    function render() {
      var tb = '<span data-pin="1" class="demo-row-flex" style="gap:4px">' + [['win', 'Windows 11'], ['mac', 'macOS'], ['linux', 'Linux']].map(function (x) { return '<button class="mock-btn' + (os === x[0] ? ' active' : '') + '" data-os="' + x[0] + '">' + x[1] + '</button>'; }).join('') + '</span><div class="demo-spacer"></div><button class="mock-btn primary" data-pin="3" data-j>Query --state JSON</button>';
      var body = '<div class="mock-main"><div class="demo-grid-2" data-pin="2">' + matrix[os].map(function (v, i) { return fileRow(v[0], 'var(--accent)', ['Enum', 'Trash', 'Watch', 'Shell'][i], v[1]); }).join('') + '</div>' +
        (showJson ? '<pre class="demo-note" style="font-family:var(--font-mono);color:var(--text)">{\n  "version": 1,\n  "activeTab": "D:\\\\dev\\\\SharpExplorer",\n  "dualPane": false,\n  "selection": ["PLAN.md"]\n}</pre>' : '') + '</div>';
      el.innerHTML = winChrome('Platform Parity, UIA & --state IPC', os.toUpperCase(), tb, body, 'Lazy AutomationPeer for Narrator/NVDA', 'Read-only pipe');
      el.querySelectorAll('[data-os]').forEach(function (b) { b.addEventListener('click', function () { os = b.dataset.os; render(); }); });
      el.querySelector('[data-j]').addEventListener('click', function () { showJson = !showJson; render(); });
      h.refreshPins();
    }
    render();
  };

  /* 47. flaticon-uicons-icon-pack */
  D['flaticon-uicons-icon-pack'] = function (el, f, h) {
    var styleKey = 'rr';
    var activeCat = 'all';
    var styles = {
      lucide: { name: 'Current Lucide', prefix: 'LucideIcon.cs:', sep: '', sw: 1.6, join: 'round', cap: 'round', solid: false, rx: 2, size: '~12 KB (mixed w/ Material)', note: '42 stroke paths + ~25 inline Material paths' },
      rr: { name: 'UIcons Regular Rounded', prefix: 'fi-rr-', sep: '', sw: 1.7, join: 'round', cap: 'round', solid: false, rx: 3.5, size: '~95 KB subset TTF', note: 'Cohesive rounded outlines across entire app' },
      br: { name: 'UIcons Bold Rounded', prefix: 'fi-br-', sep: '', sw: 2.4, join: 'round', cap: 'round', solid: false, rx: 3.5, size: '~105 KB subset TTF', note: 'High-contrast bold strokes for HiDPI clarity' },
      sr: { name: 'UIcons Solid Rounded', prefix: 'fi-sr-', sep: '', sw: 1.4, join: 'round', cap: 'round', solid: true, rx: 3.5, size: '~92 KB subset TTF', note: 'Filled active states & crisp small badges' },
      rs: { name: 'UIcons Regular Straight', prefix: 'fi-rs-', sep: '', sw: 1.7, join: 'miter', cap: 'square', solid: false, rx: 0, size: '~90 KB subset TTF', note: 'Crisp geometric sharp corners (Win11 look)' }
    };

    var CATALOG = [
      // Drives & Network (7)
      { cat: 'drives', id: 'drive-local', label: 'Local SSD / NVMe', token: 'disk', src: 'DriveLocal', color: '#60a5fa' },
      { cat: 'drives', id: 'drive-hdd', label: 'Mechanical HDD', token: 'hdd', src: 'DriveHdd', color: '#38bdf8' },
      { cat: 'drives', id: 'drive-usb', label: 'USB / Removable', token: 'usb-pendrive', src: 'DriveExternal', color: '#34d399' },
      { cat: 'drives', id: 'drive-net', label: 'Network (Online)', token: 'network-cloud', src: 'DriveNetwork', color: '#818cf8' },
      { cat: 'drives', id: 'drive-net-off', label: 'Network (Offline)', token: 'cloud-disabled', src: 'DriveNetworkOffline', color: '#f87171' },
      { cat: 'drives', id: 'drive-optical', label: 'Optical CD / DVD', token: 'disc', src: 'DriveOptical', color: '#94a3b8' },
      { cat: 'drives', id: 'eject', label: 'Safe Eject USB', token: 'eject', src: 'Eject', color: '#fbbf24' },

      // Sidebar & Places (12)
      { cat: 'sidebar', id: 'home', label: 'Home', token: 'home', src: 'Home', color: 'var(--text)' },
      { cat: 'sidebar', id: 'desktop', label: 'Desktop', token: 'computer', src: 'Desktop', color: 'var(--text)' },
      { cat: 'sidebar', id: 'documents', label: 'Documents', token: 'document', src: 'Documents', color: 'var(--text)' },
      { cat: 'sidebar', id: 'downloads', label: 'Downloads', token: 'download', src: 'Downloads', color: '#34d399' },
      { cat: 'sidebar', id: 'pin', label: 'Pin / Quick Access', token: 'thumbtack', src: 'Pin', color: '#60a5fa' },
      { cat: 'sidebar', id: 'cloud', label: 'Cloud / OneDrive', token: 'cloud', src: 'Cloud', color: '#38bdf8' },
      { cat: 'sidebar', id: 'wsl', label: 'WSL / Linux', token: 'terminal', src: 'Terminal', color: '#f59e0b' },
      { cat: 'sidebar', id: 'library', label: 'Libraries', token: 'books', src: 'Library', color: '#a78bfa' },
      { cat: 'sidebar', id: 'smartphone', label: 'Phone / MTP', token: 'smartphone', src: 'Smartphone', color: '#34d399' },
      { cat: 'sidebar', id: 'trash', label: 'Recycle Bin', token: 'trash', src: 'Trash', color: '#f87171' },
      { cat: 'sidebar', id: 'folder', label: 'Folder / Group', token: 'folder', src: 'Folder', color: '#f5b942' },
      { cat: 'sidebar', id: 'rail', label: 'Sidebar Rail', token: 'sidebar', src: 'SidebarRail', color: 'var(--text)' },

      // Toolbar & Views (21)
      { cat: 'toolbar', id: 'back', label: 'Back', token: 'arrow-left', src: 'Back', color: 'var(--text)' },
      { cat: 'toolbar', id: 'forward', label: 'Forward', token: 'arrow-right', src: 'Forward', color: 'var(--text)' },
      { cat: 'toolbar', id: 'up', label: 'Up Folder', token: 'arrow-up', src: 'Up', color: 'var(--text)' },
      { cat: 'toolbar', id: 'refresh', label: 'Refresh', token: 'refresh', src: 'Refresh', color: 'var(--text)' },
      { cat: 'toolbar', id: 'search', label: 'Search', token: 'search', src: 'Search', color: 'var(--text)' },
      { cat: 'toolbar', id: 'plus', label: 'New Tab / Add', token: 'plus', src: 'Plus', color: 'var(--text)' },
      { cat: 'toolbar', id: 'close', label: 'Close', token: 'cross', src: 'Close', color: 'var(--text)' },
      { cat: 'toolbar', id: 'chev-down', label: 'Chevron Down', token: 'angle-small-down', src: 'ChevronDown', color: 'var(--muted)' },
      { cat: 'toolbar', id: 'chev-right', label: 'Chevron Right', token: 'angle-small-right', src: 'ChevronRight', color: 'var(--muted)' },
      { cat: 'toolbar', id: 'layers', label: 'Group By', token: 'layers', src: 'Layers', color: '#60a5fa' },
      { cat: 'toolbar', id: 'details', label: 'Details View', token: 'table-list', src: 'Details', color: 'var(--text)' },
      { cat: 'toolbar', id: 'list', label: 'List View', token: 'list', src: 'List', color: 'var(--text)' },
      { cat: 'toolbar', id: 'grid-sm', label: 'Small Grid', token: 'apps', src: 'GridSm', color: 'var(--text)' },
      { cat: 'toolbar', id: 'grid-md', label: 'Medium Grid', token: 'grid', src: 'GridMd', color: 'var(--text)' },
      { cat: 'toolbar', id: 'grid-lg', label: 'Large Grid', token: 'picture', src: 'GridLg', color: '#60a5fa' },
      { cat: 'toolbar', id: 'size-pct', label: 'Folder Size %', token: 'chart-histogram', src: 'SizePercent', color: '#38bdf8' },
      { cat: 'toolbar', id: 'dual-pane', label: 'Dual Pane', token: 'columns-2', src: 'DualPane', color: '#60a5fa' },
      { cat: 'toolbar', id: 'preview-pane', label: 'Preview Pane', token: 'layout-fluid', src: 'PreviewPane', color: '#60a5fa' },
      { cat: 'toolbar', id: 'sun', label: 'Light Theme', token: 'sun', src: 'ThemeSun', color: '#fbbf24' },
      { cat: 'toolbar', id: 'moon', label: 'Dark Theme', token: 'moon', src: 'ThemeMoon', color: '#a78bfa' },
      { cat: 'toolbar', id: 'settings', label: 'Settings', token: 'settings', src: 'Settings', color: 'var(--text)' },

      // Context Menus & Files (18)
      { cat: 'menus', id: 'open', label: 'Open', token: 'folder-open', src: 'menu:Open', color: '#f5b942' },
      { cat: 'menus', id: 'open-tab', label: 'Open New Tab', token: 'add-document', src: 'menu:NewTab', color: '#60a5fa' },
      { cat: 'menus', id: 'cut', label: 'Cut', token: 'scissors', src: 'menu:Cut', color: 'var(--text)' },
      { cat: 'menus', id: 'copy', label: 'Copy', token: 'copy', src: 'menu:Copy', color: 'var(--text)' },
      { cat: 'menus', id: 'paste', label: 'Paste', token: 'clipboard', src: 'menu:Paste', color: 'var(--text)' },
      { cat: 'menus', id: 'link', label: 'Copy Path', token: 'link-alt', src: 'menu:CopyPath', color: 'var(--text)' },
      { cat: 'menus', id: 'rename', label: 'Rename', token: 'pencil', src: 'Rename', color: 'var(--text)' },
      { cat: 'menus', id: 'bulk-rename', label: 'Bulk Rename', token: 'edit', src: 'menu:BulkRename', color: '#a78bfa' },
      { cat: 'menus', id: 'delete', label: 'Delete', token: 'trash', src: 'menu:Delete', color: '#f87171' },
      { cat: 'menus', id: 'preview', label: 'Quick Preview', token: 'eye', src: 'menu:Preview', color: '#38bdf8' },
      { cat: 'menus', id: 'checksum', label: 'Checksums', token: 'shield-check', src: 'menu:Checksums', color: '#34d399' },
      { cat: 'menus', id: 'term-here', label: 'Terminal Here', token: 'terminal', src: 'menu:Terminal', color: '#f59e0b' },
      { cat: 'menus', id: 'reveal', label: 'Reveal Explorer', token: 'arrow-up-right-from-square', src: 'menu:Reveal', color: 'var(--text)' },
      { cat: 'menus', id: 'info', label: 'Properties', token: 'info', src: 'menu:Properties', color: '#60a5fa' },
      { cat: 'menus', id: 'folder-add', label: 'New Folder', token: 'folder-add', src: 'menu:NewFolder', color: '#f5b942' },
      { cat: 'menus', id: 'file', label: 'File', token: 'file', src: 'File', color: 'var(--text)' },
      { cat: 'menus', id: 'video', label: 'Video File', token: 'film', src: 'Video', color: '#a78bfa' },
      { cat: 'menus', id: 'compare', label: 'Compare Panes', token: 'code-compare', src: 'menu:Compare', color: '#38bdf8' }
    ];

    var CAT_TABS = [
      { id: 'all', label: 'All' },
      { id: 'drives', label: 'Drives & Network' },
      { id: 'sidebar', label: 'Sidebar & Places' },
      { id: 'toolbar', label: 'Toolbar & Views' },
      { id: 'menus', label: 'Context Menus & Files' }
    ];

    function drawGlyph(id, st, color) {
      var fill = st.solid ? color : 'none';
      var stroke = st.solid ? 'none' : color;
      var sw = st.solid ? 0 : st.sw;
      var cut = 'var(--surface2)';
      var rx = st.rx;
      var rxs = Math.max(0.4, rx * 0.65);
      var open = '<svg width="18" height="18" viewBox="0 0 24 24" fill="' + fill + '" stroke="' + stroke + '" stroke-width="' + sw + '" stroke-linecap="' + st.cap + '" stroke-linejoin="' + st.join + '" style="flex-shrink:0">';
      var stOnly = 'fill="none" stroke="' + color + '" stroke-width="' + (st.solid ? 2.0 : st.sw) + '"';
      var inv = 'fill="none" stroke="' + (st.solid ? cut : color) + '" stroke-width="' + (st.solid ? 1.8 : st.sw) + '"';
      var dot = 'fill="' + (st.solid ? cut : color) + '" stroke="none"';

      switch (id) {
        case 'drive-local':
          return open + '<rect x="3" y="6" width="18" height="12" rx="' + rx + '"/><line x1="3" y1="13" x2="21" y2="13" ' + inv + '/><circle cx="7.5" cy="15.6" r="1" ' + dot + '/><circle cx="11" cy="15.6" r="1" ' + dot + '/></svg>';
        case 'drive-hdd':
          return open + '<rect x="5" y="2.5" width="14" height="19" rx="' + rx + '"/><circle cx="12" cy="10" r="4.4" ' + inv + '/><circle cx="12" cy="10" r="1.2" ' + dot + '/><line x1="8" y1="18.2" x2="11.2" y2="12.6" ' + inv + '/><circle cx="15.5" cy="18.2" r="0.9" ' + dot + '/></svg>';
        case 'drive-usb':
          return open + '<rect x="7" y="9" width="10" height="12" rx="' + rx + '"/><rect x="9" y="3.5" width="6" height="5.5" rx="' + Math.min(1, rx) + '" ' + stOnly + '/><line x1="11" y1="6" x2="11" y2="6.2" ' + stOnly + '/><line x1="13" y1="6" x2="13" y2="6.2" ' + stOnly + '/><line x1="12" y1="13" x2="12" y2="17" ' + inv + '/></svg>';
        case 'drive-net':
          return open + '<rect x="4" y="4" width="16" height="10" rx="' + rx + '"/><line x1="12" y1="14" x2="12" y2="18.5" ' + stOnly + '/><line x1="6" y1="19" x2="18" y2="19" ' + stOnly + '/><rect x="9.5" y="17.5" width="5" height="3" rx="0.8" fill="' + color + '" stroke="none"/></svg>';
        case 'drive-net-off':
          return open + '<rect x="4" y="4" width="16" height="10" rx="' + rx + '" opacity="' + (st.solid ? '0.8' : '1') + '"/><line x1="12" y1="14" x2="12" y2="18.5" ' + stOnly + '/><line x1="6" y1="19" x2="18" y2="19" ' + stOnly + '/><line x1="3" y1="3" x2="21" y2="21" stroke="' + color + '" stroke-width="2.1"/></svg>';
        case 'drive-optical':
          return open + '<circle cx="12" cy="12" r="9"/><circle cx="12" cy="12" r="2.8" fill="' + (st.solid ? cut : 'none') + '" stroke="' + (st.solid ? cut : color) + '" stroke-width="' + (st.solid ? 1.5 : st.sw) + '"/><line x1="13.8" y1="10.2" x2="18.4" y2="5.6" ' + inv + '/></svg>';
        case 'eject':
          return open + '<polygon points="12,5 5,13.5 19,13.5" stroke-linejoin="' + st.join + '"/><rect x="5" y="16.5" width="14" height="2.8" rx="' + Math.min(1.2, rxs) + '"/></svg>';
        case 'home':
          return open + '<path d="M3.5 10.5L12 3.5L20.5 10.5V19.5A' + rxs + ' ' + rxs + ' 0 0 1 ' + (20.5 - rxs) + ' 20.5H' + (3.5 + rxs) + 'A' + rxs + ' ' + rxs + ' 0 0 1 3.5 19.5Z"/><rect x="9.5" y="13.5" width="5" height="7" ' + (st.solid ? 'fill="' + cut + '" stroke="none"' : '') + '/></svg>';
        case 'desktop':
          return open + '<rect x="3" y="4" width="18" height="12" rx="' + rx + '"/><line x1="12" y1="16" x2="12" y2="20" ' + stOnly + '/><line x1="8" y1="20" x2="16" y2="20" ' + stOnly + '/></svg>';
        case 'documents':
          return open + '<path d="M6 3H14L19 8V20A1 1 0 0 1 18 21H6A1 1 0 0 1 5 20V4A1 1 0 0 1 6 3Z"/><line x1="8.5" y1="12" x2="15.5" y2="12" ' + inv + '/><line x1="8.5" y1="15.8" x2="13.5" y2="15.8" ' + inv + '/></svg>';
        case 'downloads':
          return open + '<line x1="12" y1="3.5" x2="12" y2="15" ' + stOnly + '/><polyline points="7.5,10.5 12,15 16.5,10.5" ' + stOnly + '/><path d="M4.5 18V20H19.5V18" ' + stOnly + '/></svg>';
        case 'pin':
          return open + '<path d="M14 4L20 10L17 13L15 12L11 16L12 18L10 20L6 16L3.5 20.5L8 18L4 14L6 12L8 13L12 9L11 7Z"/></svg>';
        case 'cloud':
          return open + '<path d="M6.8 18.5H17.5A4 4 0 0 0 17.8 10.6A5.6 5.6 0 0 0 7.1 9.5A4.6 4.6 0 0 0 6.8 18.5Z"/></svg>';
        case 'wsl':
        case 'term-here':
          return open + '<rect x="3" y="4.5" width="18" height="15" rx="' + rx + '"/><polyline points="7,9.5 10.5,12 7,14.5" ' + inv + '/><line x1="12.5" y1="14.5" x2="16.5" y2="14.5" ' + inv + '/></svg>';
        case 'library':
          return open + '<rect x="3.5" y="4.5" width="4" height="15" rx="' + Math.min(1, rxs) + '"/><rect x="9.5" y="4.5" width="4" height="15" rx="' + Math.min(1, rxs) + '"/><polygon points="15.5,5.5 19.5,4.5 21,18.5 17,19.5"/></svg>';
        case 'smartphone':
          return open + '<rect x="7" y="3" width="10" height="18" rx="' + Math.max(1, rx * 0.8) + '"/><circle cx="12" cy="17.5" r="0.9" ' + dot + '/></svg>';
        case 'trash':
        case 'delete':
          return open + '<rect x="6" y="7" width="12" height="13" rx="' + rxs + '"/><line x1="4" y1="7" x2="20" y2="7" ' + stOnly + '/><line x1="9.5" y1="4" x2="14.5" y2="4" ' + stOnly + '/></svg>';
        case 'folder':
          return open + '<path d="M3 6.8A' + rxs + ' ' + rxs + ' 0 0 1 ' + (3 + rxs) + ' 4.5H9L11 6.5H19.2A1.8 1.8 0 0 1 21 8.3V17.7A' + rxs + ' ' + rxs + ' 0 0 1 ' + (21 - rxs) + ' 19.5H' + (3 + rxs) + 'A' + rxs + ' ' + rxs + ' 0 0 1 3 17.7Z"/></svg>';
        case 'rail':
          return open + '<rect x="3" y="4" width="18" height="16" rx="' + rx + '"/><line x1="9" y1="4" x2="9" y2="20" ' + inv + '/></svg>';
        case 'back':
          return open + '<line x1="19" y1="12" x2="5" y2="12" ' + stOnly + '/><polyline points="11,6 5,12 11,18" ' + stOnly + '/></svg>';
        case 'forward':
          return open + '<line x1="5" y1="12" x2="19" y2="12" ' + stOnly + '/><polyline points="13,6 19,12 13,18" ' + stOnly + '/></svg>';
        case 'up':
          return open + '<line x1="12" y1="19" x2="12" y2="5" ' + stOnly + '/><polyline points="6,11 12,5 18,11" ' + stOnly + '/></svg>';
        case 'refresh':
          return open + '<path d="M20 12A8 8 0 1 1 17.5 6.2" ' + stOnly + '/><polyline points="20,4.5 20,10 14.5,10" ' + stOnly + '/></svg>';
        case 'search':
          return open + '<circle cx="10.8" cy="10.8" r="6.2"/><line x1="15.5" y1="15.5" x2="20" y2="20" ' + stOnly + '/></svg>';
        case 'plus':
          return open + '<line x1="12" y1="5" x2="12" y2="19" ' + stOnly + '/><line x1="5" y1="12" x2="19" y2="12" ' + stOnly + '/></svg>';
        case 'close':
          return open + '<line x1="6.5" y1="6.5" x2="17.5" y2="17.5" ' + stOnly + '/><line x1="17.5" y1="6.5" x2="6.5" y2="17.5" ' + stOnly + '/></svg>';
        case 'chev-down':
          return open + '<polyline points="6,9.5 12,15.5 18,9.5" ' + stOnly + '/></svg>';
        case 'chev-right':
          return open + '<polyline points="9.5,6 15.5,12 9.5,18" ' + stOnly + '/></svg>';
        case 'layers':
          return open + '<polygon points="12,3.5 3,8.5 12,13.5 21,8.5"/><polyline points="3,13 12,18 21,13" ' + stOnly + '/><polyline points="3,17 12,21.5 21,17" ' + stOnly + '/></svg>';
        case 'details':
          return open + '<rect x="3" y="4" width="18" height="4" rx="' + Math.min(1, rxs) + '"/><line x1="3" y1="12" x2="21" y2="12" ' + stOnly + '/><line x1="3" y1="16" x2="21" y2="16" ' + stOnly + '/><line x1="3" y1="20" x2="15" y2="20" ' + stOnly + '/></svg>';
        case 'list':
          return open + '<circle cx="4.5" cy="7" r="1.1" fill="' + color + '" stroke="none"/><line x1="8" y1="7" x2="20" y2="7" ' + stOnly + '/><circle cx="4.5" cy="12" r="1.1" fill="' + color + '" stroke="none"/><line x1="8" y1="12" x2="20" y2="12" ' + stOnly + '/><circle cx="4.5" cy="17" r="1.1" fill="' + color + '" stroke="none"/><line x1="8" y1="17" x2="20" y2="17" ' + stOnly + '/></svg>';
        case 'grid-sm':
          return open + [4, 10, 16].map(function (gx) { return [4, 10, 16].map(function (gy) { return '<rect x="' + gx + '" y="' + gy + '" width="4" height="4" rx="' + Math.min(1, rxs * 0.5) + '"/>'; }).join(''); }).join('') + '</svg>';
        case 'grid-md':
          return open + '<rect x="4" y="4" width="6.5" height="6.5" rx="' + Math.min(1.6, rxs) + '"/><rect x="13.5" y="4" width="6.5" height="6.5" rx="' + Math.min(1.6, rxs) + '"/><rect x="4" y="13.5" width="6.5" height="6.5" rx="' + Math.min(1.6, rxs) + '"/><rect x="13.5" y="13.5" width="6.5" height="6.5" rx="' + Math.min(1.6, rxs) + '"/></svg>';
        case 'grid-lg':
          return open + '<rect x="3" y="4.5" width="18" height="15" rx="' + rx + '"/><circle cx="8.5" cy="9" r="1.4" ' + dot + '/><polyline points="4,17 9,12 13,15.5 16,13 20,17" ' + inv + '/></svg>';
        case 'size-pct':
          return open + '<rect x="3.5" y="5" width="9" height="3" rx="0.8"/><rect x="3.5" y="10.5" width="6" height="3" rx="0.8"/><rect x="3.5" y="16" width="11" height="3" rx="0.8"/><line x1="20" y1="6.5" x2="15.5" y2="17.5" ' + stOnly + '/></svg>';
        case 'dual-pane':
          return open + '<rect x="3" y="4" width="18" height="16" rx="' + rx + '"/><line x1="12" y1="4" x2="12" y2="20" ' + inv + '/></svg>';
        case 'preview-pane':
          return open + '<rect x="3" y="4" width="18" height="16" rx="' + rx + '"/><line x1="10.5" y1="4" x2="10.5" y2="20" ' + inv + '/><polyline points="12.5,16 15.5,12.5 18.5,16" ' + inv + '/></svg>';
        case 'sun':
          return open + '<circle cx="12" cy="12" r="4"/><line x1="12" y1="2.5" x2="12" y2="5" ' + stOnly + '/><line x1="12" y1="19" x2="12" y2="21.5" ' + stOnly + '/><line x1="2.5" y1="12" x2="5" y2="12" ' + stOnly + '/><line x1="19" y1="12" x2="21.5" y2="12" ' + stOnly + '/><line x1="5.2" y1="5.2" x2="7" y2="7" ' + stOnly + '/><line x1="17" y1="17" x2="18.8" y2="18.8" ' + stOnly + '/><line x1="18.8" y1="5.2" x2="17" y2="7" ' + stOnly + '/><line x1="7" y1="17" x2="5.2" y2="18.8" ' + stOnly + '/></svg>';
        case 'moon':
          return open + '<path d="M20.5 13A8.5 8.5 0 1 1 11 3.5A6.8 6.8 0 0 0 20.5 13Z"/></svg>';
        case 'settings':
          return open + '<rect x="4" y="4" width="16" height="16" rx="' + (rx + 1.5) + '"/><circle cx="12" cy="12" r="3.4" fill="' + (st.solid ? cut : 'none') + '" stroke="' + (st.solid ? cut : color) + '" stroke-width="' + (st.solid ? 1.8 : st.sw) + '"/></svg>';
        case 'open':
          return open + '<path d="M3 7A' + rxs + ' ' + rxs + ' 0 0 1 ' + (3 + rxs) + ' 5H9L11 7H18.5A1.5 1.5 0 0 1 20 8.5V10H6L3 18Z"/><path d="M5.5 10H21.2L19 19H3.5Z"/></svg>';
        case 'open-tab':
          return open + '<path d="M5 4H13L18 9V20H5Z"/><line x1="11.5" y1="12" x2="11.5" y2="17" ' + inv + '/><line x1="9" y1="14.5" x2="14" y2="14.5" ' + inv + '/></svg>';
        case 'cut':
          return open + '<circle cx="6.5" cy="7" r="2.6"/><circle cx="6.5" cy="17" r="2.6"/><line x1="8.8" y1="8.5" x2="19" y2="17" ' + stOnly + '/><line x1="8.8" y1="15.5" x2="19" y2="7" ' + stOnly + '/></svg>';
        case 'copy':
          return open + '<rect x="8.5" y="8" width="11.5" height="12.5" rx="' + rxs + '"/><path d="M5 15.5V5A1.5 1.5 0 0 1 6.5 3.5H15" ' + stOnly + '/></svg>';
        case 'paste':
          return open + '<rect x="5" y="5" width="14" height="15.5" rx="' + rxs + '"/><rect x="8.5" y="3" width="7" height="3.5" rx="0.8" fill="' + color + '" stroke="none"/></svg>';
        case 'link':
          return open + '<path d="M10 14L14 10" ' + stOnly + '/><path d="M8.5 15.5L6.5 17.5A3 3 0 0 1 2.5 13.5L5.5 10.5A3 3 0 0 1 9.5 10.5" ' + stOnly + '/><path d="M15.5 8.5L17.5 6.5A3 3 0 0 1 21.5 10.5L18.5 13.5A3 3 0 0 1 14.5 13.5" ' + stOnly + '/></svg>';
        case 'rename':
        case 'bulk-rename':
          return open + '<path d="M4 20H8L19 9L15 5L4 16Z"/><line x1="12.5" y1="20" x2="20" y2="20" ' + stOnly + '/></svg>';
        case 'preview':
          return open + '<path d="M2.5 12S6 5.5 12 5.5S21.5 12 21.5 12S18 18.5 12 18.5S2.5 12 2.5 12Z"/><circle cx="12" cy="12" r="2.8" fill="' + (st.solid ? cut : 'none') + '" stroke="' + (st.solid ? cut : color) + '" stroke-width="' + (st.solid ? 1.7 : st.sw) + '"/></svg>';
        case 'checksum':
          return open + '<path d="M12 3L4.5 6V11.8C4.5 16.5 7.7 19.8 12 21.2C16.3 19.8 19.5 16.5 19.5 11.8V6Z"/><polyline points="8.8,12 11,14.2 15.5,9.5" ' + inv + '/></svg>';
        case 'reveal':
          return open + '<path d="M18 13V18.5A1.5 1.5 0 0 1 16.5 20H5.5A1.5 1.5 0 0 1 4 18.5V7.5A1.5 1.5 0 0 1 5.5 6H11" ' + stOnly + '/><polyline points="14.5,4 20,4 20,9.5" ' + stOnly + '/><line x1="10.5" y1="13.5" x2="19.5" y2="4.5" ' + stOnly + '/></svg>';
        case 'info':
          return open + '<circle cx="12" cy="12" r="9"/><line x1="12" y1="11" x2="12" y2="16" ' + inv + '/><circle cx="12" cy="7.6" r="0.9" ' + dot + '/></svg>';
        case 'folder-add':
          return open + '<path d="M3 7A' + rxs + ' ' + rxs + ' 0 0 1 ' + (3 + rxs) + ' 4.8H9L11 6.8H19A1.8 1.8 0 0 1 20.8 8.6V17.6A' + rxs + ' ' + rxs + ' 0 0 1 ' + (20.8 - rxs) + ' 19.4H' + (3 + rxs) + 'A' + rxs + ' ' + rxs + ' 0 0 1 3 17.6Z"/><line x1="12" y1="10.2" x2="12" y2="15.8" ' + inv + '/><line x1="9.2" y1="13" x2="14.8" y2="13" ' + inv + '/></svg>';
        case 'file':
          return open + '<path d="M6 3H14L19 8V20A1 1 0 0 1 18 21H6A1 1 0 0 1 5 20V4A1 1 0 0 1 6 3Z"/><polyline points="14,3 14,8 19,8" ' + inv + '/></svg>';
        case 'video':
          return open + '<rect x="3" y="5.5" width="13.5" height="13" rx="' + rx + '"/><polygon points="16.5,10 21.5,7 21.5,17 16.5,14"/></svg>';
        case 'compare':
          return open + '<rect x="3" y="4.5" width="7" height="15" rx="' + rxs + '"/><rect x="14" y="4.5" width="7" height="15" rx="' + rxs + '"/><line x1="10" y1="9.5" x2="14" y2="9.5" ' + stOnly + '/><line x1="10" y1="14.5" x2="14" y2="14.5" ' + stOnly + '/></svg>';
        default:
          return open + '<circle cx="12" cy="12" r="7"/></svg>';
      }
    }

    function render() {
      var st = styles[styleKey];
      var filtered = activeCat === 'all' ? CATALOG : CATALOG.filter(function (i) { return i.cat === activeCat; });

      var tb = '<span data-pin="1" class="demo-row-flex" style="gap:4px;flex-wrap:wrap">' +
        ['lucide', 'rr', 'br', 'sr', 'rs'].map(function (k) {
          return '<button class="mock-btn' + (styleKey === k ? ' active' : '') + '" data-st="' + k + '">' + styles[k].name.replace('UIcons ', '') + '</button>';
        }).join('') + '</span>';

      var tabsHtml = '<div style="display:flex;gap:5px;flex-wrap:wrap;margin-bottom:8px">' +
        CAT_TABS.map(function (t) {
          var cnt = t.id === 'all' ? CATALOG.length : CATALOG.filter(function (i) { return i.cat === t.id; }).length;
          return '<button class="mock-btn' + (activeCat === t.id ? ' active' : '') + '" data-cat="' + t.id + '">' + esc(t.label) + ' <span style="opacity:.7">(' + cnt + ')</span></button>';
        }).join('') + '</div>';

      var cardsHtml = '<div style="display:grid;grid-template-columns:repeat(auto-fill,minmax(132px,1fr));gap:6px;max-height:290px;overflow-y:auto;padding-right:3px">' +
        filtered.map(function (it) {
          var tok = styleKey === 'lucide' ? it.src : (st.prefix + it.token);
          return '<div style="padding:7px 8px;border-radius:7px;background:var(--surface2);border:1px solid var(--border);display:flex;align-items:center;gap:8px;min-width:0">' +
            drawGlyph(it.id, st, it.color) +
            '<div style="min-width:0;overflow:hidden">' +
              '<div style="font-size:11px;font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis">' + esc(it.label) + '</div>' +
              '<div style="font-size:9.5px;color:var(--muted);font-family:var(--font-mono);white-space:nowrap;overflow:hidden;text-overflow:ellipsis">' + esc(tok) + '</div>' +
            '</div>' +
          '</div>';
        }).join('') + '</div>';

      var body = '<div class="mock-main">' +
        '<div data-pin="2">' + tabsHtml + cardsHtml + '</div>' +
        '<div class="viz-callout-strip ' + (styleKey === 'lucide' ? 'amber' : 'green') + '" data-pin="3" style="margin-top:8px">' +
          drawGlyph('checksum', st, styleKey === 'lucide' ? 'var(--amber)' : 'var(--green)') +
          '<span><strong>' + CATALOG.length + ' total icons mapped</strong> (42 LucideIcon.cs + ~25 inline Material paths) · <strong>' + esc(st.name) + '</strong> (' + esc(st.size) + ') — ' + esc(st.note) + ' · <em>Free requires "UIcons by Flaticon" attribution; Premium omits it.</em></span>' +
        '</div>' +
      '</div>';

      el.innerHTML = winChrome('Flaticon UIcons Complete Catalog', 'flaticon.com/uicons/interface-icons', tb, body, 'Subsetted offline assets · 100% NativeAOT', styleKey === 'lucide' ? 'Mixed families' : filtered.length + ' shown');
      el.querySelectorAll('[data-st]').forEach(function (b) {
        b.addEventListener('click', function () { styleKey = b.dataset.st; render(); });
      });
      el.querySelectorAll('[data-cat]').forEach(function (b) {
        b.addEventListener('click', function () { activeCat = b.dataset.cat; render(); });
      });
      h.refreshPins();
    }
    render();
  };
})();
