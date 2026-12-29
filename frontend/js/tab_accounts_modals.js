// Tab 1 (Modals): Thêm hàng loạt, Sửa acc, Gán hàng loạt, Soi SKH, Soi X-Quang & Xuất acc
window.MX = window.MX || {};

(function () {
  const shared = (window.MX._acc = window.MX._acc || {});

  function openBulkAddModal() {
    const st = window.MX.state;
    const defSv = (st.servers && st.servers[0] && st.servers[0].id) || 'sv1';
    const defProf = (st.profiles && st.profiles[0] && st.profiles[0].id) || 'prof_tdlt';
    const privOn = window.MX.privacy.isOn();
    const body = `
      <div class="field">
        <label>Dán danh sách tài khoản (mỗi dòng 1 acc — hỗ trợ <code>user|pass</code>, <code>user|pass|proxy</code> hoặc <code>user|pass|sv|map|zone|nhóm|proxy</code>)</label>
        <textarea id="m-add-raw" class="${privOn ? 'privacy-mask-text' : ''}" rows="6" placeholder="taikhoan01|matkhau01&#10;taikhoan02|matkhau02|103.1.2.3:8080:u:p&#10;taikhoan03|matkhau03|7|1|0|TD-Aru"></textarea>
      </div>
      <div class="form-grid">
        <div class="field"><label>Nhóm / Tag mặc định</label><input type="text" id="m-add-tag" placeholder="Vd: Dan-TD-1" /></div>
        <div class="field"><label>Server mặc định</label><select id="m-add-sv">${shared.serverOptionsHtml(defSv)}</select></div>
        <div class="field"><label>Farm Profile</label><select id="m-add-prof">${shared.profileOptionsHtml(defProf)}</select></div>
        <div class="field"><label>Map farm</label><select id="m-add-map">${shared.mapOptionsHtml(-1)}</select></div>
        <div class="field"><label>Chiến thuật Khu</label>
          <select id="m-add-zmode">
            <option value="profile">Theo Profile</option>
            <option value="empty">Tự tìm khu vắng nhất</option>
            <option value="fixed">Khu cố định</option>
          </select>
        </div>
        <div class="field"><label>Số Khu (nếu cố định)</label><input type="number" id="m-add-zid" value="0" min="0" max="99" /></div>
        <div class="field" style="grid-column:span 2;">
          <label>Proxy (chọn sẵn hoặc dán proxy riêng cho acc ở ngay bên dưới)</label>
          <select id="m-add-prx">${shared.proxyOptionsHtml('auto')}</select>
          ${shared.renderCustomProxyBlock('m-add-prx', '')}
        </div>
      </div>
    `;
    window.MX.modal.open('＋ Thêm Tài Khoản Hàng Loạt', body, [
      { label: 'Hủy', cls: 'btn-secondary', onClick: () => window.MX.modal.close() },
      {
        label: 'Thêm Vào Bảng',
        cls: 'btn-primary',
        onClick: async () => {
          try {
            const rawText = document.getElementById('m-add-raw').value;
            if (!rawText.trim()) {
              window.MX.toast('Vui lòng dán ít nhất 1 dòng tài khoản (user|pass)!', 'err');
              return;
            }
            const customPrx = document.getElementById('m-add-prx-custom').value.trim();
            const res = await window.MX.api.AddAccountsBulk({
              raw_text: rawText,
              tag: document.getElementById('m-add-tag').value,
              server_id: document.getElementById('m-add-sv').value,
              profile_id: document.getElementById('m-add-prof').value,
              map_id: parseInt(document.getElementById('m-add-map').value, 10),
              zone_mode: document.getElementById('m-add-zmode').value,
              zone_id: parseInt(document.getElementById('m-add-zid').value, 10) || 0,
              proxy_id: customPrx ? 'custom' : document.getElementById('m-add-prx').value,
              custom_proxy: customPrx,
            });
            window.MX.modal.close();
            if (res.added > 0) {
              // Đảm bảo acc mới nhập hiện ngay trong bảng (không bị ẩn bởi bộ lọc/nhóm cũ)
              shared.ui.filter = 'all';
              shared.ui.search = '';
              shared.ui.tagFilter = '';
              shared.ui.serverFilter = '';
              shared.ui.profileFilter = '';
              const sEl = document.getElementById('acc-search');
              if (sEl) sEl.value = '';
              document.querySelectorAll('#acc-chips .chip').forEach((c) => c.classList.toggle('active', c.dataset.f === 'all'));
            }
            window.MX.toast(`Đã thêm ${res.added} acc (bỏ qua ${res.skipped} dòng trùng/lỗi).`, 'ok');
            await window.MX.refreshBootstrap();
          } catch (err) {
            window.MX.toast(String(err), 'err');
          }
        }
      }
    ]);
    shared.bindCustomProxyBlock('m-add-prx', 'm-add-prx', () => {
      const el = document.getElementById('m-add-sv');
      return el ? el.value : '';
    });
  }

  function openEditAccountModal(id) {
    const row = (window.MX.state.rows || []).find((r) => r.account.id === id);
    if (!row) return;
    const a = row.account;
    const esc = window.MX.esc;
    const priv = window.MX.privacy;
    const privOn = priv.isOn();
    const initPrxId = a.custom_proxy ? 'custom' : (a.proxy_id || 'auto');
    const body = `
      <div class="form-grid">
        <div class="field"><label>Tên đăng nhập</label><input type="${privOn ? 'password' : 'text'}" id="e-user" value="${esc(a.username)}" /></div>
        <div class="field"><label>Mật khẩu mới (để trống = giữ nguyên)</label><input type="password" id="e-pass" placeholder="••••••••" /></div>
        <div class="field"><label>Nhóm / Tag</label><input type="${privOn ? 'password' : 'text'}" id="e-tag" value="${esc(a.tag || '')}" /></div>
        <div class="field"><label>Server</label><select id="e-sv">${shared.serverOptionsHtml(a.server_id)}</select></div>
        <div class="field"><label>Farm Profile</label><select id="e-prof">${shared.profileOptionsHtml(a.profile_id)}</select></div>
        <div class="field"><label>Map farm</label><select id="e-map">${shared.mapOptionsHtml(a.map_id)}</select></div>
        <div class="field"><label>Chiến thuật Khu</label>
          <select id="e-zmode">
            <option value="profile" ${a.zone_mode === 'profile' ? 'selected' : ''}>Theo Profile</option>
            <option value="empty" ${a.zone_mode === 'empty' ? 'selected' : ''}>Tự tìm khu vắng nhất</option>
            <option value="fixed" ${a.zone_mode === 'fixed' ? 'selected' : ''}>Khu cố định</option>
          </select>
        </div>
        <div class="field"><label>Số Khu cố định</label><input type="number" id="e-zid" value="${a.zone_id || 0}" min="0" max="99" /></div>
        <div class="field"><label>Tọa độ X (Up Đệ)</label><input type="number" id="e-cx" value="${a.coord_x || 0}" /></div>
        <div class="field"><label>Tọa độ Y (Up Đệ)</label><input type="number" id="e-cy" value="${a.coord_y || 0}" /></div>
        <div class="field" style="grid-column:span 2;">
          <label>Proxy (chọn sẵn hoặc nhập proxy riêng cho acc này bên dưới)</label>
          <select id="e-prx">${shared.proxyOptionsHtml(initPrxId)}</select>
          ${shared.renderCustomProxyBlock('e-prx', a.custom_proxy || '')}
        </div>
        <div class="field" style="grid-column:span 2;"><label>Ghi chú</label><input type="${privOn ? 'password' : 'text'}" id="e-note" value="${esc(a.note || '')}" /></div>
      </div>
    `;
    window.MX.modal.open(`✎ Sửa Tài Khoản: ${priv.maskUser(a.username, a.id)}`, body, [
      { label: 'Hủy', cls: 'btn-secondary', onClick: () => window.MX.modal.close() },
      {
        label: 'Lưu Thay Đổi',
        cls: 'btn-primary',
        onClick: async () => {
          try {
            const newUsername = document.getElementById('e-user').value.trim();
            if (!newUsername) {
              window.MX.toast('Tên đăng nhập không được để trống!', 'err');
              return;
            }
            const customPrx = document.getElementById('e-prx-custom').value.trim();
            await window.MX.api.UpdateAccount({
              ...a,
              username: newUsername,
              password: document.getElementById('e-pass').value,
              tag: document.getElementById('e-tag').value.trim(),
              server_id: document.getElementById('e-sv').value,
              profile_id: document.getElementById('e-prof').value,
              map_id: parseInt(document.getElementById('e-map').value, 10),
              zone_mode: document.getElementById('e-zmode').value,
              zone_id: parseInt(document.getElementById('e-zid').value, 10) || 0,
              coord_x: parseInt(document.getElementById('e-cx').value, 10) || 0,
              coord_y: parseInt(document.getElementById('e-cy').value, 10) || 0,
              proxy_id: customPrx ? 'custom' : document.getElementById('e-prx').value,
              custom_proxy: customPrx,
              note: document.getElementById('e-note').value.trim(),
            });
            window.MX.modal.close();
            window.MX.toast('Đã lưu tài khoản.', 'ok');
            await window.MX.refreshBootstrap();
          } catch (err) {
            window.MX.toast(String(err), 'err');
          }
        }
      }
    ]);
    shared.bindCustomProxyBlock('e-prx', 'e-prx', () => {
      const el = document.getElementById('e-sv');
      return el ? el.value : '';
    });
  }

  function openBulkAssignModal(ids) {
    const body = `
      <div class="text-dim">Tick vào trường nào bạn muốn ghi đè cho <b>${ids.length} tài khoản</b> đã chọn:</div>
      <div class="form-grid">
        <div class="field">
          <label class="check-row"><input type="checkbox" id="ba-chk-tag" /> Đổi Nhóm / Tag</label>
          <input type="text" id="ba-tag" placeholder="Vd: Dan-SKH-1" />
        </div>
        <div class="field">
          <label class="check-row"><input type="checkbox" id="ba-chk-sv" /> Đổi Server</label>
          <select id="ba-sv">${shared.serverOptionsHtml('')}</select>
        </div>
        <div class="field">
          <label class="check-row"><input type="checkbox" id="ba-chk-prof" /> Đổi Farm Profile (áp dụng live!)</label>
          <select id="ba-prof">${shared.profileOptionsHtml('')}</select>
        </div>
        <div class="field">
          <label class="check-row"><input type="checkbox" id="ba-chk-map" /> Đổi Map</label>
          <select id="ba-map">${shared.mapOptionsHtml(-1)}</select>
        </div>
        <div class="field">
          <label class="check-row"><input type="checkbox" id="ba-chk-zone" /> Đổi Khu</label>
          <div style="display:flex;gap:6px;">
            <select id="ba-zmode" style="flex:1;"><option value="profile">Theo Profile</option><option value="empty">Khu vắng</option><option value="fixed">Cố định</option></select>
            <input type="number" id="ba-zid" value="0" style="width:70px;" />
          </div>
        </div>
        <div class="field" style="grid-column:span 2;">
          <label class="check-row"><input type="checkbox" id="ba-chk-prx" /> Đổi Proxy</label>
          <select id="ba-prx">${shared.proxyOptionsHtml('auto')}</select>
          ${shared.renderCustomProxyBlock('ba-prx', '')}
        </div>
      </div>
    `;
    window.MX.modal.open(`🏷️ Gán Cấu Hình Hàng Loạt (${ids.length} acc)`, body, [
      { label: 'Hủy', cls: 'btn-secondary', onClick: () => window.MX.modal.close() },
      {
        label: 'Áp Dụng Ngay',
        cls: 'btn-primary',
        onClick: async () => {
          try {
            const customPrx = document.getElementById('ba-prx-custom').value.trim();
            await window.MX.api.BulkAssignAccounts({
              ids,
              set_tag: document.getElementById('ba-chk-tag').checked,
              tag: document.getElementById('ba-tag').value,
              set_server: document.getElementById('ba-chk-sv').checked,
              server_id: document.getElementById('ba-sv').value,
              set_profile: document.getElementById('ba-chk-prof').checked,
              profile_id: document.getElementById('ba-prof').value,
              set_map: document.getElementById('ba-chk-map').checked,
              map_id: parseInt(document.getElementById('ba-map').value, 10),
              set_zone: document.getElementById('ba-chk-zone').checked,
              zone_mode: document.getElementById('ba-zmode').value,
              zone_id: parseInt(document.getElementById('ba-zid').value, 10) || 0,
              set_proxy: document.getElementById('ba-chk-prx').checked,
              proxy_id: customPrx ? 'custom' : document.getElementById('ba-prx').value,
              custom_proxy: customPrx,
            });
            window.MX.modal.close();
            window.MX.toast(`Đã cập nhật ${ids.length} tài khoản!`, 'ok');
            await window.MX.refreshBootstrap();
          } catch (err) {
            window.MX.toast(String(err), 'err');
          }
        }
      }
    ]);
    shared.bindCustomProxyBlock('ba-prx', 'ba-prx', () => {
      const el = document.getElementById('ba-sv');
      return el ? el.value : '';
    }, () => {
      const chk = document.getElementById('ba-chk-prx');
      if (chk) chk.checked = true;
    });
    const autoCheck = (inputId, chkId) => {
      const el = document.getElementById(inputId);
      const chk = document.getElementById(chkId);
      if (el && chk) {
        const mark = () => { chk.checked = true; };
        el.addEventListener('change', mark);
        el.addEventListener('input', mark);
      }
    };
    autoCheck('ba-tag', 'ba-chk-tag');
    autoCheck('ba-sv', 'ba-chk-sv');
    autoCheck('ba-prof', 'ba-chk-prof');
    autoCheck('ba-map', 'ba-chk-map');
    autoCheck('ba-zmode', 'ba-chk-zone');
    autoCheck('ba-zid', 'ba-chk-zone');
  }

  function openAccountLootModal(id) {
    const row = (window.MX.state.rows || []).find((r) => r.account.id === id);
    if (!row) return;
    const esc = window.MX.esc;
    const accRep = ((window.MX.state.loot_report && window.MX.state.loot_report.accounts) || []).find((x) => x.account_id === id);
    const sets = (accRep && accRep.sets && accRep.sets.length > 0)
      ? accRep.sets
      : ((window.MX.state.loot_report && window.MX.state.loot_report.global_sets) || []).map((s) => ({
          set_name: s.set_name, short_name: s.short_name, planet: s.planet, counts: [0, 0, 0, 0, 0], code: '0-0-0-0-0', total_items: 0
        }));
    const fmtCode = (code) => window.MX.LootTab && window.MX.LootTab.renderCodeDigits
      ? window.MX.LootTab.renderCodeDigits(code)
      : esc(code || '0-0-0-0-0');

    const matrixHtml = `
      <div class="small-sub" style="margin-bottom:4px;">Quy ước 5 số: <b>Áo - Quần - Găng - Giày - Rada</b> (0 = chưa có)</div>
      <table class="data-table">
        <thead><tr><th>Set SKH</th><th>Mã 5 món</th><th>Áo</th><th>Quần</th><th>Găng</th><th>Giày</th><th>Rada</th></tr></thead>
        <tbody>
          ${sets.map((s) => {
            const c = s.counts || [0, 0, 0, 0, 0];
            return `
              <tr>
                <td><b>${esc(s.set_name)}</b> <span class="badge ${s.planet === 'TĐ' ? 'b-td' : (s.planet === 'NM' ? 'b-nm' : (s.planet === 'XD' ? 'b-xd' : 'b-buff'))}">${s.planet === 'ALL' ? 'Chung' : esc(s.planet)}</span></td>
                <td>${fmtCode(s.code || '0-0-0-0-0')}</td>
                ${c.map((n) => `<td class="${n > 0 ? 'text-gold' : 'text-dim'}" style="font-weight:${n > 0 ? '700' : '400'};">${n}</td>`).join('')}
              </tr>
            `;
          }).join('')}
        </tbody>
      </table>
    `;

    const items = row.runtime.loot || [];
    const itemsHtml = items.length === 0
      ? `<div class="text-dim" style="margin-top:6px;">Chưa có món đồ SKH / Sao nào trong hành trang &amp; rương nhà.</div>`
      : `<div style="font-weight:700;color:#fde68a;margin-top:6px;">Chi tiết từng món đang giữ (${items.length})</div>
        <table class="data-table"><thead><tr><th>Vị trí</th><th>Món</th><th>Loại</th><th>Set SKH</th><th>Sao</th></tr></thead><tbody>` +
        items.map((it) => `
          <tr>
            <td><span class="badge ${it.location === 'box' ? 'b-store' : 'b-sell'}">${it.location === 'box' ? 'Rương nhà' : 'Hành trang'}</span></td>
            <td><b>${esc(it.name)}</b></td>
            <td>${esc(it.slot)}</td>
            <td class="text-gold">${it.is_skh ? 'Set ' + esc(it.set_name) : '—'}</td>
            <td class="text-sky">${it.stars > 0 ? it.stars + ' ★' : '—'}</td>
          </tr>
        `).join('') + `</tbody></table>`;

    window.MX.modal.open(`🏆 Bảng SKH 0-0-0-0-0 — ${window.MX.privacy.maskUser(row.account.username, row.account.id)}`, matrixHtml + itemsHtml, [
      { label: 'Đóng', cls: 'btn-primary', onClick: () => window.MX.modal.close() }
    ]);
  }

  function buildXRayInnerHtml(row) {
    const a = row.account;
    const rt = row.runtime;
    const esc = window.MX.esc;
    const priv = window.MX.privacy;
    const dispChar = priv.maskChar(rt.char_name, 'Chưa vào game');
    const modeLabel = rt.running ? (rt.headless ? '👻 Treo ngầm Headless (0 cửa sổ)' : '👁 Có cửa sổ') : '● Đang nghỉ';
    const expTxt = (typeof rt.last_exp_sec === 'number' && rt.last_exp_sec >= 0)
      ? (rt.last_exp_sec <= 15
          ? `<span class="text-green">⚡ Đang ăn TN sống (${rt.last_exp_sec}s trước)</span>`
          : (rt.last_exp_sec <= 45
              ? `<span class="text-gold">⏳ ${rt.last_exp_sec}s chưa thấy TN</span>`
              : `<span class="text-red">⚠ ${rt.last_exp_sec}s không ăn TN (Watchdog đang theo dõi)</span>`))
      : `<span class="text-dim">Chưa bắt đầu farm</span>`;
    const events = Array.isArray(rt.recent_events) ? rt.recent_events : [];
    const logsHtml = events.length === 0
      ? `<div class="text-dim" style="padding:10px;">Chưa có lịch sử hoạt động trong phiên này.</div>`
      : events.map((line) => `<div style="padding:3px 0;border-bottom:1px solid rgba(255,255,255,0.06);font-family:Consolas,monospace;font-size:11.5px;">${esc(priv.maskText(line))}</div>`).join('');

    return `
      <div class="form-grid" style="margin-bottom:10px;">
        <div class="card" style="padding:10px;margin:0;">
          <div style="font-weight:700;color:#fde68a;margin-bottom:6px;">📡 Trạng Thái Tiến Trình &amp; Vị Trí</div>
          <div class="small-sub"><b>Chế độ:</b> ${modeLabel} ${rt.pid ? `· PID ${rt.pid}` : ''} ${rt.ram_mb ? `· ${rt.ram_mb} MB` : ''}</div>
          <div class="small-sub"><b>Nhân vật:</b> ${esc(dispChar)} (${esc(rt.planet || '—')}) · <b>Server:</b> ${esc(row.server_name || a.server_id)}</div>
          <div class="small-sub"><b>Bản đồ:</b> ${esc(rt.map_name || '—')} ${rt.in_private_map ? '<span class="badge b-buff">🎫 Map Riêng</span>' : `(K${rt.zone_id} · ${rt.zone_players}/${rt.zone_max || 15})`}</div>
          <div class="small-sub"><b>Tọa độ:</b> (${rt.cx || 0}, ${rt.cy || 0}) · <b>Proxy:</b> ${esc(priv.maskProxyLabel(row.proxy_label))}</div>
          <div class="small-sub"><b>Trạng thái FSM:</b> ${shared.fsmBadge(rt, a)} — ${esc(priv.maskText(rt.status_text || '—'))}</div>
        </div>
        <div class="card" style="padding:10px;margin:0;">
          <div style="font-weight:700;color:#93c5fd;margin-bottom:6px;">⚔️ Nhịp Chiến Đấu &amp; Buff (Không Cần Mở Hình)</div>
          <div class="small-sub"><b>Nhịp ăn TN:</b> ${expTxt}</div>
          <div class="small-sub"><b>Tốc độ farm:</b> <b class="text-green">${rt.hits_per_min || 0} nhịp TN/phút</b> (tổng phiên: ${rt.total_hits || 0})</div>
          <div class="small-sub"><b>Mục tiêu:</b> ${esc(rt.target_mob || 'Đang quét quái...')}</div>
          <div class="small-sub"><b>Chiêu đang dùng:</b> <span class="text-sky">${esc(rt.active_skill || '—')}</span></div>
          <div class="small-sub"><b>Buff:</b> TDLT ${rt.has_tdlt_active ? '✓' : '✗'} (${rt.tdlt_minutes || 0}p) · Cỏ ${rt.has_lucky_grass ? '✓' : '✗'} ${rt.ticket_remain ? `· 🎫 Vé: <b class="text-gold">${esc(rt.ticket_remain)}</b>` : ''}</div>
          <div class="small-sub"><b>Túi / Rương:</b> T ${rt.bag_used || 0}/${rt.bag_max || 0} · R ${rt.box_used || 0}/${rt.box_max || 0} · <b>Ngọc:</b> 💎${rt.gem || 0}/${rt.gem_lock || 0}</div>
        </div>
      </div>
      <div style="font-weight:700;color:#cbd5e1;margin-bottom:6px;">📜 25 Bước Hoạt Động Gần Nhất Của Riêng Acc Này (Tự cập nhật Live)</div>
      <div id="xray-log-scroll" style="max-height:240px;overflow:auto;background:#0b101b;border:1px solid var(--border);border-radius:8px;padding:8px 10px;">
        ${logsHtml}
      </div>
    `;
  }

  function refreshOpenXRayIfNeeded() {
    if (!shared.ui.xrayId) return;
    const backdrop = document.getElementById('modal-backdrop');
    const rootEl = document.getElementById('xray-live-root');
    if (!backdrop || backdrop.classList.contains('hidden') || !rootEl) {
      shared.ui.xrayId = '';
      return;
    }
    const row = (window.MX.state.rows || []).find((r) => r.account.id === shared.ui.xrayId);
    if (!row) {
      shared.ui.xrayId = '';
      return;
    }
    const prevScrollEl = document.getElementById('xray-log-scroll');
    const prevScroll = prevScrollEl ? prevScrollEl.scrollTop : 0;
    rootEl.innerHTML = buildXRayInnerHtml(row);
    const nextScrollEl = document.getElementById('xray-log-scroll');
    if (nextScrollEl) nextScrollEl.scrollTop = prevScroll;
  }

  function openAccountXRayModal(id) {
    const row = (window.MX.state.rows || []).find((r) => r.account.id === id);
    if (!row) return;
    shared.ui.xrayId = id;
    const a = row.account;
    const rt = row.runtime;
    const dispUser = window.MX.privacy.maskUser(a.username, a.id);
    const body = `<div id="xray-live-root">${buildXRayInnerHtml(row)}</div>`;

    const footBtns = [];
    if (rt.running && rt.headless) {
      footBtns.push({
        label: '👁 Mở có hình cầm tay',
        cls: 'btn-sky',
        onClick: async () => {
          shared.ui.xrayId = '';
          window.MX.modal.close();
          try {
            await window.MX.api.StartVisible([id]);
            window.MX.toast('👁 Đang mở lại tab ở chế độ có hình...', 'ok');
          } catch (err) {
            window.MX.toast(String(err), 'err');
          }
        }
      });
    } else if (rt.running && !rt.headless) {
      footBtns.push({
        label: '👻 Chuyển Treo ngầm',
        cls: 'btn-secondary',
        onClick: async () => {
          shared.ui.xrayId = '';
          window.MX.modal.close();
          try {
            await window.MX.api.StartHeadless([id]);
            window.MX.toast('👻 Đang chuyển sang Treo ngầm Headless...', 'ok');
          } catch (err) {
            window.MX.toast(String(err), 'err');
          }
        }
      });
    }
    footBtns.push({
      label: 'Đóng',
      cls: 'btn-primary',
      onClick: () => {
        shared.ui.xrayId = '';
        window.MX.modal.close();
      }
    });
    window.MX.modal.open(`🩻 Soi X-Quang Live — ${dispUser}`, body, footBtns);
  }

  function openExportModal() {
    const ids = Array.from(shared.ui.selected);
    const privOn = window.MX.privacy.isOn();
    const body = privOn
      ? `<div class="card text-gold">🙈 Đang bật chế độ <b>Che TK</b> — tạm khóa xuất danh sách để tránh lộ tài khoản / mật khẩu khi quay demo hoặc chụp màn hình. Tắt nút <b>Đang Che TK</b> trên thanh công cụ nếu bạn cần xuất thật nhé!</div>`
      : `
      <div class="check-grid">
        <label class="check-row"><input type="checkbox" id="ex-only-skh" /> Chỉ xuất acc có đồ SKH</label>
        <label class="check-row"><input type="checkbox" id="ex-pass" /> Kèm mật khẩu</label>
      </div>
      <textarea id="ex-out" rows="9" readonly placeholder="Bấm Tạo Danh Sách để xuất..."></textarea>
    `;
    if (privOn) {
      window.MX.modal.open('⤓ Xuất Danh Sách Tài Khoản (Đang Che TK)', body, [
        { label: 'Đóng', cls: 'btn-primary', onClick: () => window.MX.modal.close() }
      ]);
      return;
    }
    window.MX.modal.open(`⤓ Xuất Danh Sách Tài Khoản (${ids.length > 0 ? ids.length + ' đã chọn' : 'Tất cả'})`, body, [
      {
        label: 'Tạo Danh Sách',
        cls: 'btn-secondary',
        onClick: async () => {
          try {
            const txt = await window.MX.api.ExportAccountsText(
              ids,
              document.getElementById('ex-only-skh').checked,
              document.getElementById('ex-pass').checked
            );
            document.getElementById('ex-out').value = txt || '(Không có tài khoản nào thỏa điều kiện)';
          } catch (err) {
            window.MX.toast(String(err), 'err');
          }
        }
      },
      {
        label: 'Copy Clipboard',
        cls: 'btn-primary',
        onClick: async () => {
          const outEl = document.getElementById('ex-out');
          const val = outEl ? outEl.value : '';
          if (!val || val.startsWith('(Không có')) {
            window.MX.toast('Hãy bấm Tạo Danh Sách trước khi Copy nhé!', 'info');
            return;
          }
          try {
            if (navigator.clipboard && navigator.clipboard.writeText) {
              await navigator.clipboard.writeText(val);
            } else if (outEl) {
              outEl.select();
              document.execCommand('copy');
            }
            window.MX.toast('Đã copy danh sách ra Clipboard!', 'ok');
          } catch (_) {
            if (outEl) {
              outEl.select();
              document.execCommand('copy');
              window.MX.toast('Đã copy danh sách ra Clipboard!', 'ok');
            }
          }
        }
      }
    ]);
  }

  Object.assign(shared, {
    openBulkAddModal,
    openEditAccountModal,
    openBulkAssignModal,
    openAccountLootModal,
    buildXRayInnerHtml,
    refreshOpenXRayIfNeeded,
    openAccountXRayModal,
    openExportModal,
  });
})();
