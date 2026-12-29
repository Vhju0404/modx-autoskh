// Tab 1 (Actions): Menu chuột phải, thao tác hàng loạt & helper Proxy cho bảng Tài Khoản
window.MX = window.MX || {};

(function () {
  const shared = (window.MX._acc = window.MX._acc || {});

  function openContextMenu(x, y, ids) {
    const cm = document.getElementById('ctx-menu');
    const items = [
      { label: `▶ Chạy theo Profile (${ids.length} acc)`, act: 'start' },
      { label: `👻 Treo ngầm không cửa sổ (${ids.length} acc)`, act: 'start_headless' },
      { label: `👁 Mở có hình cầm tay (${ids.length} acc)`, act: 'open_visible' },
      { label: '🩻 Soi X-Quang chi tiết acc', act: 'xray' },
      { label: `⏹ Dừng (${ids.length} acc)`, act: 'stop' },
      { label: '↻ Khởi động lại', act: 'restart' },
      { sep: true },
      { label: '🔀 Gửi lệnh: Đổi khu vắng ngay', act: 'switch_zone' },
      { label: '🏠 Gửi lệnh: Ép về nhà cất đồ', act: 'force_store' },
      { label: '💰 Gửi lệnh: Ép đi bán rác', act: 'force_sell' },
      { label: '⏸ Tạm dừng Auto (cầm tay)', act: 'pause' },
      { label: '▶ Tiếp tục Auto', act: 'resume' },
      { label: '👾 Ẩn / Hiện hình ảnh quái', act: 'toggle_mob' },
      { label: '🧍 Ẩn / Hiện nhân vật & phụ kiện', act: 'toggle_char' },
      { label: '🎒 Chuyển Hành trang Dọc / Ngang', act: 'toggle_inv' },
      { label: '⚡ Bật / Tắt đánh xóa anim', act: 'toggle_fastatk' },
      { label: '🌑 Bật/Tắt màn đen VPS', act: 'black' },
      { sep: true },
      { label: '🏷️ Gán Nhóm / Profile / Map / Proxy', act: 'assign' },
      { label: '↺ Reset cờ Hoàn thành (Done)', act: 'reset_done' },
      { label: '🗑 Xóa tài khoản đã chọn', act: 'delete', danger: true },
    ];
    cm.innerHTML = items.map((it) => it.sep
      ? `<div class="ctx-sep"></div>`
      : `<button type="button" class="ctx-item ${it.danger ? 'danger' : ''}" data-act="${it.act}">${it.label}</button>`
    ).join('');
    cm.classList.remove('hidden');
    const menuW = cm.offsetWidth || 230;
    const menuH = cm.offsetHeight || 420;
    cm.style.left = `${Math.max(8, Math.min(x, window.innerWidth - menuW - 8))}px`;
    cm.style.top = `${Math.max(8, Math.min(y, window.innerHeight - menuH - 8))}px`;

    cm.querySelectorAll('.ctx-item').forEach((btn) => {
      btn.onclick = async () => {
        cm.classList.add('hidden');
        await executeBulkAction(btn.dataset.act, ids);
      };
    });
  }

  async function executeBulkAction(act, ids) {
    try {
      if (act === 'start') {
        if (typeof window.MX.chooseRunModeModal === 'function') {
          window.MX.chooseRunModeModal(
            `▶ Chạy ${ids.length} tài khoản SKH`,
            'Chọn chế độ mở cho các tài khoản đã chọn:',
            async (mode) => {
              if (mode === 'headless') {
                await window.MX.api.StartHeadless(ids);
                window.MX.toast(`👻 Đang chạy ẩn tab ${ids.length} acc (Rust IOCP)...`, 'ok');
              } else {
                await window.MX.api.StartVisible(ids);
                window.MX.toast(`👁 Đang mở hiện tab ${ids.length} acc (Rust 30 FPS)...`, 'ok');
              }
            }
          );
          return;
        }
        await window.MX.api.StartSelected(ids);
        window.MX.toast(`Đang mở ${ids.length} tài khoản (giãn nhịp tự động)...`, 'ok');
      } else if (act === 'start_headless') {
        await window.MX.api.StartHeadless(ids);
        window.MX.toast(`👻 Đang mở ${ids.length} tài khoản Treo ngầm (Headless 0 cửa sổ)...`, 'ok');
      } else if (act === 'open_visible') {
        await window.MX.api.StartVisible(ids);
        window.MX.toast(`Đang mở ${ids.length} tài khoản ở chế độ CÓ CỬA SỔ...`, 'ok');
      } else if (act === 'xray') {
        if (ids.length > 0) shared.openAccountXRayModal(ids[0]);
      } else if (act === 'stop') {
        await window.MX.api.StopSelected(ids);
        window.MX.toast(`Đã dừng ${ids.length} tài khoản.`);
      } else if (act === 'restart') {
        await window.MX.api.RestartSelected(ids);
        window.MX.toast(`Đang khởi động lại ${ids.length} tài khoản...`, 'ok');
      } else if (act === 'assign') {
        shared.openBulkAssignModal(ids);
      } else if (act === 'switch_zone') {
        const n = await window.MX.api.SendHotCommand(ids, 'switch_zone', '');
        window.MX.toast(`Đã gửi lệnh đổi khu vắng tới ${n} tab đang chạy.`, 'ok');
      } else if (act === 'force_store') {
        const n = await window.MX.api.SendHotCommand(ids, 'force_store', '');
        window.MX.toast(`Đã ép ${n} tab về nhà cất đồ.`, 'ok');
      } else if (act === 'force_sell') {
        const n = await window.MX.api.SendHotCommand(ids, 'force_sell', '');
        window.MX.toast(`Đã ép ${n} tab đi bán đồ rác.`, 'ok');
      } else if (act === 'pause') {
        const n = await window.MX.api.SendHotCommand(ids, 'pause', '');
        window.MX.toast(`Đã tạm dừng auto trên ${n} tab.`);
      } else if (act === 'resume') {
        const n = await window.MX.api.SendHotCommand(ids, 'resume', '');
        window.MX.toast(`Đã tiếp tục auto trên ${n} tab.`, 'ok');
      } else if (act === 'black') {
        const n = await window.MX.api.SendHotCommand(ids, 'toggle_black_screen', '');
        window.MX.toast(`Đã bật/tắt màn đen VPS cho ${n} tab.`);
      } else if (act === 'toggle_mob') {
        const n = await window.MX.api.SendHotCommand(ids, 'toggle_mob_graphics', '');
        window.MX.toast(`Đã chuyển Ẩn/Hiện hình quái cho ${n} tab.`);
      } else if (act === 'toggle_char') {
        const n = await window.MX.api.SendHotCommand(ids, 'toggle_char_graphics', '');
        window.MX.toast(`Đã chuyển Ẩn/Hiện nhân vật & phụ kiện cho ${n} tab.`);
      } else if (act === 'toggle_inv') {
        const n = await window.MX.api.SendHotCommand(ids, 'toggle_inventory_mode', '');
        window.MX.toast(`Đã chuyển Hành trang Dọc / Ngang cho ${n} tab.`);
      } else if (act === 'toggle_fastatk') {
        const n = await window.MX.api.SendHotCommand(ids, 'toggle_fast_attack', '');
        window.MX.toast(`Đã bật/tắt Đánh quái xóa anim cho ${n} tab.`);
      } else if (act === 'reset_done') {
        await window.MX.api.ResetDoneAccounts(ids);
        window.MX.toast(`Đã reset trạng thái Done cho ${ids.length} tài khoản.`, 'ok');
      } else if (act === 'delete') {
        if (!confirm(`Xóa vĩnh viễn ${ids.length} tài khoản đã chọn?`)) return;
        await window.MX.api.DeleteAccounts(ids);
        ids.forEach((id) => shared.ui.selected.delete(id));
        const chkAll = document.getElementById('acc-check-all');
        if (chkAll) chkAll.checked = false;
        window.MX.toast(`Đã xóa sạch ${ids.length} tài khoản & dữ liệu liên quan.`);
        await window.MX.refreshBootstrap();
      }
    } catch (err) {
      window.MX.toast(String(err), 'err');
    }
  }

  function serverOptionsHtml(selectedId) {
    return (window.MX.state.servers || []).map((s) =>
      `<option value="${window.MX.esc(s.id)}" ${s.id === selectedId ? 'selected' : ''}>${window.MX.esc(s.name)} (${window.MX.esc(s.host)})</option>`
    ).join('');
  }

  function profileOptionsHtml(selectedId) {
    return (window.MX.state.profiles || []).map((p) =>
      `<option value="${window.MX.esc(p.id)}" ${p.id === selectedId ? 'selected' : ''}>${window.MX.esc(p.name)}</option>`
    ).join('');
  }

  function mapOptionsHtml(selectedId) {
    return (window.MX.state.map_presets || []).map((m) =>
      `<option value="${m.id}" ${m.id === selectedId ? 'selected' : ''}>${window.MX.esc(m.name)}</option>`
    ).join('');
  }

  function proxyOptionsHtml(selectedId) {
    const privOn = window.MX.privacy.isOn();
    const base = [
      `<option value="auto" ${selectedId === 'auto' ? 'selected' : ''}>Tự động phân bổ (theo Proxy Manager)</option>`,
      `<option value="home" ${selectedId === 'home' ? 'selected' : ''}>Home (Dùng IP gốc máy)</option>`,
      `<option value="custom" ${selectedId === 'custom' ? 'selected' : ''}>🌐 Proxy riêng (nhập trực tiếp bên dưới)</option>`,
    ];
    (window.MX.state.proxies || []).forEach((p, idx) => {
      const lbl = privOn ? `Proxy #${idx + 1} (•••.•••.•••:••• · ${p.status})` : `${p.host}:${p.port} (${p.status})`;
      base.push(`<option value="${window.MX.esc(p.id)}" ${p.id === selectedId ? 'selected' : ''}>${window.MX.esc(lbl)}</option>`);
    });
    return base.join('');
  }

  function renderCustomProxyBlock(prefix, customVal) {
    const esc = window.MX.esc;
    const privOn = window.MX.privacy.isOn();
    return `
      <div class="prx-custom-box">
        <div class="prx-custom-row">
          <input type="${privOn ? 'password' : 'text'}" id="${prefix}-custom" value="${esc(customVal || '')}" placeholder="Dán proxy riêng mọi định dạng: ip:port | ip:port:user:pass | user:pass@ip:port | socks5://..." />
          <button type="button" class="btn btn-sky btn-sm" id="${prefix}-chk">⚡ Check Proxy</button>
        </div>
        <div id="${prefix}-chk-res" class="prx-check-status text-dim">
          Nhận đủ định dạng (kể cả dán ngược <code>user:pass:ip:port</code>, <code>ip:port@user:pass</code>, dấu <code>: | , ; space</code>) · Bấm <b>Check Proxy</b> sẽ tự dò HTTP/SOCKS5!
        </div>
      </div>
    `;
  }

  function bindCustomProxyBlock(prefix, selectId, getServerId, onAutoCheckCb) {
    const sel = document.getElementById(selectId);
    const inp = document.getElementById(`${prefix}-custom`);
    const btn = document.getElementById(`${prefix}-chk`);
    const resEl = document.getElementById(`${prefix}-chk-res`);
    if (!sel || !inp || !btn || !resEl) return;

    inp.oninput = () => {
      if (inp.value.trim() !== '') {
        sel.value = 'custom';
        if (onAutoCheckCb) onAutoCheckCb();
      }
    };

    sel.onchange = () => {
      if (sel.value !== 'custom' && sel.value !== 'auto' && sel.value !== 'home') {
        inp.value = '';
      } else if (sel.value === 'auto' || sel.value === 'home') {
        inp.value = '';
      }
      if (onAutoCheckCb) onAutoCheckCb();
    };

    btn.onclick = async () => {
      let raw = inp.value.trim();
      if (!raw) {
        // Nếu ô riêng trống nhưng dropdown đang chọn 1 proxy cụ thể từ Proxy Manager -> check luôn proxy đó!
        const picked = (window.MX.state.proxies || []).find((p) => p.id === sel.value);
        if (picked) {
          raw = picked.raw || (picked.username ? `${picked.type}://${picked.username}:${picked.password}@${picked.host}:${picked.port}` : `${picked.type}://${picked.host}:${picked.port}`);
        }
      }
      if (!raw) {
        resEl.className = 'prx-check-status text-gold';
        resEl.textContent = '⚠ Hãy dán chuỗi proxy vào ô trên (hoặc chọn 1 proxy cụ thể) rồi bấm Check nhé!';
        return;
      }

      btn.disabled = true;
      btn.textContent = '⏳ Đang check...';
      resEl.className = 'prx-check-status text-sky';
      resEl.textContent = 'Đang kiểm tra kết nối thật tới máy chủ NRO (tự dò HTTP / SOCKS5)...';
      try {
        const svId = typeof getServerId === 'function' ? getServerId() : '';
        const r = await window.MX.api.CheckProxyString(raw, svId);
        if (r && r.ok) {
          resEl.className = 'prx-check-status text-green';
          resEl.textContent = `✅ ${window.MX.privacy.maskText(r.message)}`;
          if (inp.value.trim() !== '' && r.normalized) {
            inp.value = r.normalized;
            sel.value = 'custom';
          }
        } else {
          resEl.className = 'prx-check-status text-red';
          resEl.textContent = `❌ ${window.MX.privacy.maskText((r && r.message) || 'Proxy DIE hoặc sai định dạng')}`;
        }
      } catch (err) {
        resEl.className = 'prx-check-status text-red';
        resEl.textContent = `❌ Lỗi check proxy: ${String(err)}`;
      } finally {
        btn.disabled = false;
        btn.textContent = '⚡ Check Proxy';
      }
    };
  }

  Object.assign(shared, {
    openContextMenu,
    executeBulkAction,
    serverOptionsHtml,
    profileOptionsHtml,
    mapOptionsHtml,
    proxyOptionsHtml,
    renderCustomProxyBlock,
    bindCustomProxyBlock,
  });
})();
