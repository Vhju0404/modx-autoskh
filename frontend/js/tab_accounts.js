// Tab 1: Bảng Quản Lý Tài Khoản Thông Minh (Live Telemetry + Bulk Actions + Menu Chuột Phải)
window.MX = window.MX || {};

window.MX.AccountsTab = (function () {
  const shared = (window.MX._acc = window.MX._acc || {});
  const ui = {
    filter: 'all', // all | running | pending | done | skh | warn
    search: '',
    serverFilter: '',
    tagFilter: '',
    profileFilter: '',
    selected: new Set(),
    xrayId: '',
    initialized: false,
  };

  function getFilteredRows() {
    const st = window.MX.state;
    const q = ui.search.trim().toLowerCase();
    return (st.rows || []).filter((r) => {
      const a = r.account;
      const rt = r.runtime;
      if (ui.filter === 'running' && !rt.running) return false;
      if (ui.filter === 'pending' && a.done) return false;
      if (ui.filter === 'done' && !a.done) return false;
      if (ui.filter === 'skh' && (rt.skh_count || 0) <= 0) return false;
      if (ui.filter === 'mam' && !rt.is_new_member) return false;
      if (ui.filter === 'warn' && !(rt.fsm_state === 'ERROR' || rt.last_error || r.proxy_status === 'die')) return false;
      if (ui.serverFilter && a.server_id !== ui.serverFilter) return false;
      if (ui.tagFilter && (a.tag || '') !== ui.tagFilter) return false;
      if (ui.profileFilter && a.profile_id !== ui.profileFilter) return false;
      if (q) {
        const hay = `${a.username} ${a.tag || ''} ${r.server_name} ${r.profile_name} ${rt.map_name || ''} ${rt.status_text || ''}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }

  function render() {
    const root = document.getElementById('tab-accounts');
    if (!ui.initialized) {
      root.innerHTML = `
        <div class="toolbar">
          <div class="toolbar-group">
            <input type="text" id="acc-search" placeholder="🔍 Tìm tài khoản, nhóm, map, trạng thái..." style="width:240px;" />
            <select id="acc-filter-sv"><option value="">Tất cả Server</option></select>
            <select id="acc-filter-prof"><option value="">Tất cả Profile</option></select>
            <select id="acc-filter-tag"><option value="">Tất cả Nhóm</option></select>
          </div>
          <div class="toolbar-group">
            <button class="btn btn-primary" id="btn-add-acc-bulk">＋ Thêm Acc</button>
            <button class="btn btn-secondary" id="btn-export-acc">⤓ Xuất Acc</button>
          </div>
        </div>

        <div class="chip-bar" id="acc-chips">
          <button class="chip active" data-f="all">Tất cả</button>
          <button class="chip" data-f="running">Đang chạy</button>
          <button class="chip" data-f="pending">Chưa xong</button>
          <button class="chip" data-f="done">Full rương (Xong)</button>
          <button class="chip" data-f="mam">🌱 Còn mầm SKH</button>
          <button class="chip" data-f="skh">Có SKH</button>
          <button class="chip" data-f="warn">Cảnh báo / Lỗi</button>
        </div>

        <div class="bulk-bar hidden" id="acc-bulk-bar">
          <strong id="bulk-count" class="text-gold">Đã chọn 0</strong>
          <button class="btn btn-xs btn-success" data-bulk="start">▶ Chạy</button>
          <button class="btn btn-xs btn-sky" data-bulk="start_headless" title="Mở ngầm không cửa sổ (0% GPU, ~0% CPU, giảm 3× RAM)">👻 Treo ngầm</button>
          <button class="btn btn-xs btn-secondary" data-bulk="open_visible" title="Mở lại có cửa sổ game để cầm tay">👁 Mở có hình</button>
          <button class="btn btn-xs btn-danger-ghost" data-bulk="stop">⏹ Dừng</button>
          <button class="btn btn-xs btn-secondary" data-bulk="restart">↻ Mở lại</button>
          <button class="btn btn-xs btn-secondary" data-bulk="assign">🏷️ Gán hàng loạt</button>
          <button class="btn btn-xs btn-sky" data-bulk="switch_zone">🔀 Đổi khu vắng</button>
          <button class="btn btn-xs btn-sky" data-bulk="force_store">🏠 Ép cất đồ</button>
          <button class="btn btn-xs btn-sky" data-bulk="force_sell">💰 Ép bán rác</button>
          <button class="btn btn-xs btn-secondary" data-bulk="pause">⏸ Tạm dừng auto</button>
          <button class="btn btn-xs btn-secondary" data-bulk="resume">▶ Tiếp tục auto</button>
          <button class="btn btn-xs btn-secondary" data-bulk="toggle_mob">👾 Ẩn/Hiện quái</button>
          <button class="btn btn-xs btn-secondary" data-bulk="toggle_char">🧍 Ẩn/Hiện NV &amp; PK</button>
          <button class="btn btn-xs btn-secondary" data-bulk="toggle_inv">🎒 Túi Dọc/Ngang</button>
          <button class="btn btn-xs btn-secondary" data-bulk="toggle_fastatk">⚡ Đánh xóa anim</button>
          <button class="btn btn-xs btn-secondary" data-bulk="black">🌑 Màn đen VPS</button>
          <button class="btn btn-xs btn-secondary" data-bulk="reset_done">↺ Reset Done</button>
          <button class="btn btn-xs btn-danger" data-bulk="delete">🗑 Xóa</button>
        </div>

        <div class="table-wrap">
          <table class="data-table">
            <thead>
              <tr>
                <th style="width:20px;"><input type="checkbox" id="acc-check-all" /></th>
                <th style="width:18px;">#</th>
                <th>Nhóm</th>
                <th>Tài khoản / NV</th>
                <th>SV · Profile</th>
                <th>Map · Khu</th>
                <th>Ngọc · Buff</th>
                <th>Túi / Rương</th>
                <th>Đồ SKH · Sao</th>
                <th>Proxy</th>
                <th>Trạng thái</th>
                <th class="col-actions">Thao tác</th>
              </tr>
            </thead>
            <tbody id="acc-tbody"></tbody>
          </table>
        </div>
      `;
      bindStaticEvents();
      ui.initialized = true;
    }

    syncDropdownFilters();
    renderTableBody();
    updateBulkBar();
    shared.refreshOpenXRayIfNeeded();
  }

  function bindStaticEvents() {
    document.getElementById('acc-search').oninput = (e) => {
      ui.search = e.target.value;
      renderTableBody();
    };
    document.getElementById('acc-filter-sv').onchange = (e) => {
      ui.serverFilter = e.target.value;
      renderTableBody();
    };
    document.getElementById('acc-filter-prof').onchange = (e) => {
      ui.profileFilter = e.target.value;
      renderTableBody();
    };
    document.getElementById('acc-filter-tag').onchange = (e) => {
      ui.tagFilter = e.target.value;
      renderTableBody();
    };
    document.getElementById('acc-chips').addEventListener('click', (e) => {
      const btn = e.target.closest('.chip');
      if (!btn) return;
      ui.filter = btn.dataset.f;
      document.querySelectorAll('#acc-chips .chip').forEach((c) => c.classList.toggle('active', c === btn));
      renderTableBody();
    });
    document.getElementById('acc-check-all').onchange = (e) => {
      const rows = getFilteredRows();
      if (e.target.checked) rows.forEach((r) => ui.selected.add(r.account.id));
      else rows.forEach((r) => ui.selected.delete(r.account.id));
      renderTableBody();
      updateBulkBar();
    };
    document.getElementById('btn-add-acc-bulk').onclick = () => shared.openBulkAddModal();
    document.getElementById('btn-export-acc').onclick = () => shared.openExportModal();

    document.getElementById('acc-bulk-bar').addEventListener('click', async (e) => {
      const btn = e.target.closest('button[data-bulk]');
      if (!btn) return;
      const ids = Array.from(ui.selected);
      if (ids.length === 0) return;
      await shared.executeBulkAction(btn.dataset.bulk, ids);
    });
  }

  function syncDropdownFilters() {
    const st = window.MX.state;
    const svSel = document.getElementById('acc-filter-sv');
    const profSel = document.getElementById('acc-filter-prof');
    const tagSel = document.getElementById('acc-filter-tag');

    const svList = st.servers || [];
    const profList = st.profiles || [];
    const tags = Array.from(new Set((st.rows || []).map((r) => r.account.tag).filter(Boolean))).sort();

    // Nếu bộ lọc cũ trỏ vào server/profile/nhóm vừa bị xóa -> tự reset về "Tất cả" để không ẩn nhầm acc mới nhập
    if (ui.serverFilter && !svList.some((s) => s.id === ui.serverFilter)) ui.serverFilter = '';
    if (ui.profileFilter && !profList.some((p) => p.id === ui.profileFilter)) ui.profileFilter = '';
    if (ui.tagFilter && !tags.includes(ui.tagFilter)) ui.tagFilter = '';

    fillSelect(svSel, 'Tất cả Server', svList.map((s) => [s.id, s.name]), ui.serverFilter);
    fillSelect(profSel, 'Tất cả Profile', profList.map((p) => [p.id, p.name]), ui.profileFilter);
    const privOn = window.MX.privacy.isOn();
    fillSelect(tagSel, 'Tất cả Nhóm', tags.map((t, i) => [t, privOn ? `Nhóm #${i + 1}` : t]), ui.tagFilter);
  }

  function fillSelect(el, defaultLabel, items, curVal) {
    const sig = items.map((x) => x.join('=')).join('|');
    if (el.dataset.sig !== sig) {
      el.dataset.sig = sig;
      el.innerHTML = `<option value="">${window.MX.esc(defaultLabel)}</option>` +
        items.map(([v, l]) => `<option value="${window.MX.esc(v)}">${window.MX.esc(l)}</option>`).join('');
    }
    el.value = curVal;
  }

  function fsmBadge(rt, acc) {
    if (acc.done || rt.fsm_state === 'DONE') return `<span class="badge b-done">✓ XONG</span>`;
    if (rt.paused) return `<span class="badge b-pause">⏸ TẠM DỪNG</span>`;
    switch (rt.fsm_state) {
      case 'FARM': return `<span class="badge b-farm">⚔ FARM</span>`;
      case 'STORE': return `<span class="badge b-store">🏠 CẤT ĐỒ</span>`;
      case 'SELL': return `<span class="badge b-sell">💰 BÁN RÁC</span>`;
      case 'BUFF': return `<span class="badge b-buff">✨ MUA BUFF</span>`;
      case 'TRAVEL':
      case 'ZONE': return `<span class="badge b-store">🧭 DI CHUYỂN</span>`;
      case 'LOGIN': return `<span class="badge b-buff">🔑 ĐĂNG NHẬP</span>`;
      case 'DEAD': return `<span class="badge b-err">💀 HỒI SINH</span>`;
      case 'ERROR': return `<span class="badge b-err">⚠ LỖI</span>`;
      default: return `<span class="badge b-idle">● NGHỈ</span>`;
    }
  }

  function planetBadge(planet) {
    if (planet === 'TĐ') return `<span class="badge b-td">TĐ</span>`;
    if (planet === 'NM') return `<span class="badge b-nm">NM</span>`;
    if (planet === 'XD') return `<span class="badge b-xd">XD</span>`;
    return '';
  }

  function renderTableBody() {
    const tbody = document.getElementById('acc-tbody');
    if (!tbody) return;
    // Tự dọn các ID đã bị xóa khỏi tập selected để không bao giờ kẹt thanh bulk hoặc gửi nhầm ID cũ
    const validIds = new Set((window.MX.state.rows || []).map((r) => r.account.id));
    let pruned = false;
    for (const id of Array.from(ui.selected)) {
      if (!validIds.has(id)) {
        ui.selected.delete(id);
        pruned = true;
      }
    }
    if (pruned) updateBulkBar();
    const rows = getFilteredRows();
    const chkAll = document.getElementById('acc-check-all');
    if (chkAll) {
      chkAll.checked = rows.length > 0 && rows.every((r) => ui.selected.has(r.account.id));
    }
    const esc = window.MX.esc;

    if (rows.length === 0) {
      tbody.innerHTML = `<tr><td colspan="12" style="text-align:center;padding:34px;color:var(--text-dim);">Chưa có tài khoản nào khớp bộ lọc — bấm <b>＋ Thêm Acc</b> để dán danh sách tài khoản vào nhé!</td></tr>`;
      return;
    }

    const accLootMap = new Map();
    for (const accRep of ((window.MX.state.loot_report && window.MX.state.loot_report.accounts) || [])) {
      accLootMap.set(accRep.account_id, accRep);
    }

    tbody.innerHTML = rows.map((r, idx) => {
      const a = r.account;
      const rt = r.runtime;
      const checked = ui.selected.has(a.id);

      const inGame = rt.running && rt.connected && Boolean(rt.char_name) && rt.fsm_state !== 'LOGIN' && rt.fsm_state !== 'IDLE';

      const mapNameRaw = inGame
        ? (rt.map_name || ('Map ' + rt.map_id))
        : (a.map_id >= 0 ? ('Map ' + a.map_id) : 'Theo Profile');
      const privMapPill = (inGame && rt.in_private_map)
        ? `<span class="badge b-buff" style="font-size:10px;padding:1px 5px;" title="Đang ở trong Map Riêng Tư (Vé 1825)">🎫 Riêng</span>`
        : `<b>K${rt.zone_id}</b> <span class="text-dim">[${rt.zone_players}/${rt.zone_max || 15}]</span>`;
      const mapText = inGame
        ? `<span class="cell-trunc cell-map" title="${esc(mapNameRaw)} · ${rt.in_private_map ? 'Map Riêng' : ('K' + rt.zone_id + ' [' + rt.zone_players + '/' + (rt.zone_max || 15) + ']')} · (${rt.cx || 0}, ${rt.cy || 0})">${esc(mapNameRaw)}</span><span class="small-sub cell-trunc cell-map">${privMapPill}</span>`
        : (a.map_id >= 0
            ? `<span class="text-dim cell-trunc cell-map">${esc(mapNameRaw)}</span><span class="small-sub cell-trunc cell-map">${a.zone_mode === 'fixed' ? 'K' + a.zone_id : 'Khu vắng'}</span>`
            : `<span class="text-dim">Theo Profile</span>`);

      const totalGem = (rt.gem || 0) + (rt.gem_lock || 0);
      const gemCls = inGame && totalGem < 10 ? 'text-red' : 'text-sky';
      const luckBadge = rt.luck_percent > 0
        ? ` · <span class="text-green" title="${esc(rt.luck_detail || '')}">🍀+${rt.luck_percent}%</span>`
        : '';
      const titleName = rt.title_name || a.title_name || '';
      let titleShort = '';
      let titleTip = '';
      if (rt.title_name) {
        const rem = rt.title_remain ? rt.title_remain : 'OK';
        titleTip = `Danh hiệu: ${rt.title_name}${rt.title_remain ? ' (' + rt.title_remain + ')' : ''}`;
        titleShort = ` · <span class="text-gold" title="${esc(titleTip)}">🏅${esc(rem)}</span>`;
      } else if (a.title_expiry_ms > 0) {
        const remMs = a.title_expiry_ms - Date.now();
        if (remMs > 0) {
          const d = Math.floor(remMs / 86400000);
          const h = Math.floor((remMs % 86400000) / 3600000);
          const rem = d > 0 ? `${d}n${h}g` : `${h}g`;
          titleTip = `Danh hiệu: ${titleName || 'Danh hiệu'} (${rem})`;
          titleShort = ` · <span class="text-gold" title="${esc(titleTip)}">🏅${esc(rem)}</span>`;
        } else {
          titleTip = 'Danh hiệu đã hết hạn';
          titleShort = ` · <span class="text-red" title="${esc(titleTip)}">🏅Hết</span>`;
        }
      }
      const tdltTag = `${rt.has_tdlt_active ? 'TDLT' : 'Off'}:${rt.tdlt_minutes}p`;
      const ticketShort = (inGame && rt.ticket_remain)
        ? ` · <span class="text-gold" title="Thời gian Vé Riêng Tư [1825] còn lại">🎫${esc(rt.ticket_remain)}</span>`
        : '';
      const buffFullTip = `TDLT: ${rt.has_tdlt_active ? 'Bật' : 'Tắt'} (${rt.tdlt_minutes}p) · Cỏ 4 lá: ${rt.has_lucky_grass ? 'Có' : 'Chưa'}${rt.ticket_remain ? ' · Vé riêng: ' + rt.ticket_remain : ''}${titleTip ? ' · ' + titleTip : ''}`;
      const resText = inGame
        ? `<span class="cell-trunc cell-buff" title="${esc(buffFullTip)}"><span class="${gemCls}">💎${rt.gem}/${rt.gem_lock}</span>${luckBadge}</span><span class="small-sub cell-trunc cell-buff" title="${esc(buffFullTip)}">${tdltTag} · Cỏ:${rt.has_lucky_grass ? '✓' : '✗'}${ticketShort}${titleShort}</span>`
        : (titleShort ? `<span class="small-sub cell-trunc cell-buff">${titleShort.replace(/^ · /, '')}</span>` : `<span class="text-dim">—</span>`);

      const maxRam = Number((window.MX.state.settings && window.MX.state.settings.max_tab_ram_mb) || 0);
      const ramCls = (maxRam > 0 && rt.ram_mb >= maxRam) ? 'text-red' : ((maxRam > 0 && rt.ram_mb >= maxRam - 50) ? 'text-gold' : 'text-dim');
      const hlIcon = (rt.running && rt.headless) ? `<span title="Đang treo ngầm Headless không cửa sổ (siêu nhẹ VPS)">👻</span>` : '';
      const ramTag = (rt.running && rt.ram_mb > 0) ? ` · ${hlIcon}<span class="${ramCls}" title="RAM thực tế của tab game (WorkingSet)">${rt.ram_mb}MB</span>` : (hlIcon ? ` · ${hlIcon}` : '');
      const bagBox = inGame
        ? `<span class="cell-trunc cell-bag ${rt.bag_used >= rt.bag_max && rt.bag_max > 0 ? 'text-red' : ''}">T ${rt.bag_used}/${rt.bag_max}</span><span class="small-sub cell-trunc cell-bag">R ${rt.box_used}/${rt.box_max}${ramTag}</span>`
        : (rt.running && (rt.ram_mb > 0 || rt.headless)
            ? `<span class="text-dim">—</span><span class="small-sub cell-trunc cell-bag">${hlIcon}${rt.ram_mb > 0 ? `<span class="${ramCls}" title="RAM thực tế của tab game (WorkingSet)">${rt.ram_mb}MB</span>` : ''}</span>`
            : `<span class="text-dim">—</span>`);

      const mamBadge = inGame
        ? (rt.is_new_member
            ? ` <span class="badge b-farm" title="Thời gian mầm SKH còn lại">🌱${rt.mam_remain ? esc(rt.mam_remain) : 'Mầm'}</span>`
            : ` <span class="badge b-idle">Hết mầm</span>`)
        : '';

      const accLoot = accLootMap.get(a.id);
      const fmtCode = (code) => window.MX.LootTab && window.MX.LootTab.renderCodeDigits
        ? window.MX.LootTab.renderCodeDigits(code)
        : esc(code || '0-0-0-0-0');

      let lootHtml;
      if (accLoot && accLoot.sets && accLoot.sets.length > 0) {
        const lines = accLoot.sets.map((s) =>
          `<div class="acc-skh-row ${s.total_items > 0 ? 'has' : ''}"><span>${esc(s.short_name || s.set_name)}</span>${fmtCode(s.code || '0-0-0-0-0')}</div>`
        ).join('');
        const starLine = rt.star_count > 0 ? `<div class="small-sub text-sky acc-skh-star">★ ${rt.star_count} sao</div>` : '';
        lootHtml = `<div class="acc-skh-box" data-loot="${esc(a.id)}" title="Áo - Quần - Găng - Giày - Rada (bấm xem chi tiết)">${lines}${starLine}</div>`;
      } else {
        lootHtml = `<span class="acc-skh-empty" data-loot="${esc(a.id)}" title="Áo - Quần - Găng - Giày - Rada · Chưa vào game">0-0-0-0-0</span>`;
      }

      const prxCls = r.proxy_status === 'die' ? 'text-red' : (r.proxy_label.startsWith('Home') ? 'text-dim' : 'text-green');
      const priv = window.MX.privacy;
      const dispTag = priv.maskTag(a.tag);
      const dispUser = priv.maskUser(a.username, a.id);
      const dispChar = priv.maskChar(rt.char_name, a.note || 'Chưa vào game');
      const dispProxyRaw = priv.maskProxyLabel(r.proxy_label);
      const dispProxyShort = dispProxyRaw.replace(' (riêng)', ' (R)');
      const dispStatus = priv.maskText(rt.status_text || '');
      const svLabel = r.server_name || a.server_id;
      const profLabel = r.profile_name || 'Mặc định';

      const expBadge = (inGame && rt.fsm_state === 'FARM' && typeof rt.last_exp_sec === 'number' && rt.last_exp_sec >= 0)
        ? (() => {
            const cls = rt.last_exp_sec <= 15 ? 'text-green' : (rt.last_exp_sec <= 45 ? 'text-gold' : 'text-red');
            const ic = rt.last_exp_sec <= 15 ? '⚡' : (rt.last_exp_sec <= 45 ? '⏳' : '⚠');
            return ` <span class="${cls}" style="font-size:10px;font-weight:700;" title="Lần cuối ăn Tiềm Năng cách đây ${rt.last_exp_sec}s · Tốc độ ${rt.hits_per_min || 0} nhịp TN/phút (bấm để Soi X-Quang)">${ic}${rt.last_exp_sec}s · ${rt.hits_per_min || 0}/p</span>`;
          })()
        : '';

      return `
        <tr class="${checked ? 'selected' : ''}" data-id="${esc(a.id)}">
          <td><input type="checkbox" class="row-chk" data-id="${esc(a.id)}" ${checked ? 'checked' : ''} /></td>
          <td class="text-dim">${idx + 1}</td>
          <td>${dispTag ? `<span class="badge b-tag cell-trunc cell-tag" title="${esc(dispTag)}">${esc(dispTag)}</span>` : '<span class="text-dim">—</span>'}</td>
          <td>
            <div class="cell-user-row">
              <b class="cell-trunc" title="${esc(dispUser)}">${esc(dispUser)}</b>${planetBadge(rt.planet)}
            </div>
            <div class="small-sub cell-user-row" title="${esc(dispChar)}">
              <span class="cell-trunc">${esc(dispChar)}</span>${mamBadge}
            </div>
          </td>
          <td>
            <span class="cell-trunc cell-prof" title="${esc(svLabel)}">${esc(svLabel)}</span>
            <span class="small-sub cell-trunc cell-prof" title="${esc(profLabel)}">${esc(profLabel)}</span>
          </td>
          <td>${mapText}</td>
          <td>${resText}</td>
          <td>${bagBox}</td>
          <td>${lootHtml}</td>
          <td class="${prxCls}"><span class="cell-trunc cell-proxy" title="${esc(dispProxyRaw)}">${esc(dispProxyShort)}</span></td>
          <td data-xray="${esc(a.id)}" style="cursor:pointer;" title="Bấm để Soi X-Quang chi tiết acc (tọa độ, mục tiêu, tốc độ farm, 25 bước gần nhất)">
            <div class="cell-trunc cell-status">${fsmBadge(rt, a)}${expBadge}</div>
            <span class="small-sub cell-trunc cell-status" title="${esc(dispStatus)}">${esc(dispStatus)}</span>
          </td>
          <td class="col-actions">
            <div class="act-btns">
              ${rt.running
                ? `<button class="btn btn-xs btn-danger-ghost" data-act="stop" data-id="${esc(a.id)}" title="Dừng tab">⏹</button>
                   ${rt.headless
                     ? `<button class="btn btn-xs btn-sky" data-act="open_visible" data-id="${esc(a.id)}" title="Đang treo ngầm Headless — bấm để mở lại CÓ CỬA SỔ cầm tay">👁</button>`
                     : `<button class="btn btn-xs btn-sky" data-act="focus" data-id="${esc(a.id)}" title="Hiện cửa sổ game">👁</button>
                        <button class="btn btn-xs btn-secondary" data-act="start_headless" data-id="${esc(a.id)}" title="Chuyển sang Treo ngầm không cửa sổ (Headless siêu nhẹ VPS)">👻</button>`
                   }`
                : `<button class="btn btn-xs btn-success" data-act="start" data-id="${esc(a.id)}" title="Chạy acc (theo Profile)">▶</button>
                   <button class="btn btn-xs btn-sky" data-act="start_headless" data-id="${esc(a.id)}" title="Treo ngầm không cửa sổ (Headless — 0% GPU, ~0% CPU, siêu nhẹ VPS)">👻</button>`
              }
              <button class="btn btn-xs btn-secondary" data-act="edit" data-id="${esc(a.id)}" title="Sửa cấu hình acc">✎</button>
            </div>
          </td>
        </tr>
      `;
    }).join('');

    // Bind sự kiện dòng
    tbody.querySelectorAll('.row-chk').forEach((chk) => {
      chk.onchange = () => {
        if (chk.checked) ui.selected.add(chk.dataset.id);
        else ui.selected.delete(chk.dataset.id);
        chk.closest('tr').classList.toggle('selected', chk.checked);
        updateBulkBar();
      };
    });
    tbody.querySelectorAll('button[data-act]').forEach((btn) => {
      btn.onclick = async (e) => {
        e.stopPropagation();
        const id = btn.dataset.id;
        const act = btn.dataset.act;
        if (act === 'edit') {
          shared.openEditAccountModal(id);
          return;
        }
        try {
          if (act === 'start') {
            if (typeof window.MX.chooseRunModeModal === 'function') {
              window.MX.chooseRunModeModal('▶ Chạy tài khoản SKH', 'Chọn chế độ chạy cho tài khoản này:', async (mode) => {
                if (mode === 'headless') {
                  await window.MX.api.StartHeadless([id]);
                  window.MX.toast('👻 Đang chạy ẩn tab (Rust IOCP Multi-Session)...', 'ok');
                } else {
                  await window.MX.api.StartVisible([id]);
                  window.MX.toast('👁 Đang mở hiện tab (Rust 30 FPS)...', 'ok');
                }
              });
              return;
            }
            await window.MX.api.StartSelected([id]);
          }
          if (act === 'start_headless') {
            await window.MX.api.StartHeadless([id]);
            window.MX.toast('👻 Đang mở tab Treo ngầm không cửa sổ (Headless VPS)...', 'ok');
          }
          if (act === 'stop') await window.MX.api.StopSelected([id]);
          if (act === 'focus') await window.MX.api.FocusWindow(id);
          if (act === 'open_visible') {
            await window.MX.api.StartVisible([id]);
            window.MX.toast('👁 Đang mở lại tab ở chế độ có hình (cầm tay)...', 'ok');
          }
        } catch (err) {
          window.MX.toast(String(err), 'err');
        }
      };
    });
    tbody.querySelectorAll('[data-loot]').forEach((el) => {
      el.onclick = (e) => {
        e.stopPropagation();
        shared.openAccountLootModal(el.dataset.loot);
      };
    });
    tbody.querySelectorAll('[data-xray]').forEach((el) => {
      el.onclick = (e) => {
        e.stopPropagation();
        shared.openAccountXRayModal(el.dataset.xray);
      };
    });
    tbody.querySelectorAll('tr[data-id]').forEach((tr) => {
      tr.oncontextmenu = (e) => {
        e.preventDefault();
        const id = tr.dataset.id;
        if (!ui.selected.has(id)) {
          ui.selected.clear();
          ui.selected.add(id);
          renderTableBody();
          updateBulkBar();
        }
        shared.openContextMenu(e.clientX, e.clientY, Array.from(ui.selected));
      };
    });
  }

  function updateBulkBar() {
    const bar = document.getElementById('acc-bulk-bar');
    if (!bar) return;
    if (ui.selected.size > 0) {
      bar.classList.remove('hidden');
      document.getElementById('bulk-count').textContent = `Đã chọn ${ui.selected.size} acc`;
    } else {
      bar.classList.add('hidden');
    }
  }

  Object.assign(shared, { ui, fsmBadge, renderTableBody, updateBulkBar });
  return { render };
})();
