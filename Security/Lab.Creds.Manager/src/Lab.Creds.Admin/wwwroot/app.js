const state = {
  currentUser: null,
  systems: [],
  scopes: [],
  accounts: [],
  selectedSystemId: null,
  selectedSystemSubTab: 'keys',
  keys: [],
  pendingKeyId: null,
  pendingScopeId: null,
  pendingSystemId: null,
  pendingAccountId: null,
  rotateKeyId: null,
  auditPageSize: 20,
  auditPrevCursor: null,
  auditNextCursor: null,
  auditHasPrev: false,
  auditHasNext: false
};

function isSuperAdmin() {
  return state.currentUser?.role === 'SuperAdmin';
}

function isAdminOrSuper() {
  return state.currentUser?.role === 'SuperAdmin' || state.currentUser?.role === 'Admin';
}

function redirectToLogin() {
  window.location.href = '/login';
}

function getTabFromPath() {
  const path = window.location.pathname.replace(/\/+$/, '').toLowerCase();
  if (path === '/audit') return 'audit';
  if (path === '/accounts' && isSuperAdmin()) return 'accounts';
  return 'systems';
}

async function activateTab(tab, pushUrl = true) {
  if (tab === 'accounts' && !isSuperAdmin()) {
    tab = 'systems';
  }
  const targetPath = `/${tab}`;
  if (pushUrl && window.location.pathname !== targetPath) {
    history.pushState({ tab }, '', targetPath);
  }

  document.querySelectorAll('.tab').forEach((b) => {
    b.classList.toggle('active', b.dataset.tab === tab);
  });
  document.querySelectorAll('.panel').forEach((p) => p.classList.add('hidden'));
  document.getElementById(`panel-${tab}`).classList.remove('hidden');

  if (tab === 'audit') await loadAuditLogs();
  if (tab === 'accounts') await loadAccounts();
}

function activateSystemSubTab(subTab) {
  state.selectedSystemSubTab = subTab === 'scopes' ? 'scopes' : 'keys';
  document.querySelectorAll('.subtab').forEach((b) => {
    b.classList.toggle('active', b.dataset.subtab === state.selectedSystemSubTab);
  });
  document.getElementById('system-subpanel-keys').classList.toggle('hidden', state.selectedSystemSubTab !== 'keys');
  document.getElementById('system-subpanel-scopes').classList.toggle('hidden', state.selectedSystemSubTab !== 'scopes');
}

document.querySelectorAll('.subtab').forEach((btn) => {
  btn.addEventListener('click', () => activateSystemSubTab(btn.dataset.subtab));
});

async function api(url, options = {}) {
  const res = await fetch(url, {
    credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json', ...(options.headers || {}) },
    ...options
  });
  if (res.status === 401) {
    redirectToLogin();
    throw new Error('Unauthorized');
  }
  if (!res.ok) {
    const err = await res.json().catch(() => ({}));
    if (res.status === 403 && (err.code === 'PASSWORD_EXPIRED' || err.code === 'PASSWORD_CHANGE_REQUIRED')) {
      window.location.href = '/change-password';
      throw new Error(err.error || 'Password change required');
    }
    throw new Error(err.error || `HTTP ${res.status}`);
  }
  const text = await res.text();
  return text ? JSON.parse(text) : null;
}

async function init() {
  try {
    const me = await api('/api/admin/auth/me');
    if (me.passwordChangeRequired || me.passwordExpired || me.mustChangePassword) {
      window.location.href = '/change-password';
      return;
    }
    state.currentUser = me;
    document.getElementById('current-user').textContent = me.displayName || me.username;
    document.getElementById('user-menu-username').textContent = `帳號：${me.username}`;
    document.getElementById('current-role').textContent = me.role;
    document.getElementById('user-menu-expiry').textContent =
      `密碼剩餘 ${me.daysUntilPasswordExpiry} 天`;
    document.getElementById('tab-accounts').classList.toggle('hidden', !isSuperAdmin());
    document.body.classList.toggle('viewer-mode', !isAdminOrSuper());

    const banner = document.getElementById('password-expiry-banner');
    if (me.passwordExpiryWarning) {
      document.getElementById('password-expiry-banner-text').textContent =
        `提醒：您的密碼將於 ${me.daysUntilPasswordExpiry} 天後到期（超過 180 天將強制變更）。`;
      banner.classList.remove('hidden');
    } else {
      banner.classList.add('hidden');
    }

    await Promise.all([loadSystems(), loadScopes()]);
    const initialTab = getTabFromPath();
    await activateTab(initialTab, window.location.pathname === '/');
  } catch {
    redirectToLogin();
  }
}

const userMenuBtn = document.getElementById('current-user-btn');
const userMenu = document.getElementById('user-menu');

userMenuBtn.addEventListener('click', (e) => {
  e.stopPropagation();
  const isHidden = userMenu.classList.toggle('hidden');
  userMenuBtn.setAttribute('aria-expanded', String(!isHidden));
});

document.addEventListener('click', (e) => {
  if (!userMenu.contains(e.target) && e.target !== userMenuBtn) {
    userMenu.classList.add('hidden');
    userMenuBtn.setAttribute('aria-expanded', 'false');
  }
});

document.getElementById('logout-btn').addEventListener('click', async () => {
  await api('/api/admin/auth/logout', { method: 'POST' });
  redirectToLogin();
});

document.querySelectorAll('.tab').forEach((btn) => {
  btn.addEventListener('click', () => activateTab(btn.dataset.tab, true));
});

window.addEventListener('popstate', () => {
  activateTab(getTabFromPath(), false);
});

async function loadSystems() {
  state.systems = await api('/api/admin/systems');
  renderSystems();
}

function renderSystems() {
  const container = document.getElementById('systems-list');
  container.innerHTML = '';
  for (const sys of state.systems) {
    const div = document.createElement('div');
    div.className = `list-item ${sys.id === state.selectedSystemId ? 'selected' : ''}`;
    div.dataset.testid = `system-row-${sys.code}`;
    div.innerHTML = `
      <div class="row-between">
        <strong>${escapeHtml(sys.name)}</strong>
        <span class="badge ${sys.isEnabled ? 'Active' : 'Revoked'}">${sys.isEnabled ? '啟用' : '停用'}</span>
      </div>
      <div class="muted">代碼: ${escapeHtml(sys.code)} · Keys: ${sys.keyCount}</div>
      <div class="actions-bar">
        <button class="btn secondary small" data-testid="system-toggle-btn" type="button">${sys.isEnabled ? '停用' : '啟用'}</button>
        <button class="btn secondary small" data-testid="system-edit-btn" type="button">編輯</button>
        <button class="btn danger small" data-testid="system-delete-btn" type="button">刪除</button>
      </div>
    `;
    div.querySelector('[data-testid="system-toggle-btn"]').addEventListener('click', async (e) => {
      e.stopPropagation();
      await api(`/api/admin/systems/${sys.id}`, {
        method: 'PATCH',
        body: JSON.stringify({ isEnabled: !sys.isEnabled })
      });
      await loadSystems();
    });
    div.querySelector('[data-testid="system-edit-btn"]').addEventListener('click', (e) => {
      e.stopPropagation();
      openEditSystemModal(sys);
    });
    div.querySelector('[data-testid="system-delete-btn"]').addEventListener('click', (e) => {
      e.stopPropagation();
      openDeleteSystemModal(sys);
    });
    div.addEventListener('click', () => selectSystem(sys.id));
    container.appendChild(div);
  }
}

async function selectSystem(systemId) {
  state.selectedSystemId = systemId;
  const sys = state.systems.find((s) => s.id === systemId);
  document.getElementById('no-system-selected').classList.add('hidden');
  document.getElementById('key-panel').classList.remove('hidden');
  document.getElementById('selected-system-title').textContent = `${sys.name} (${sys.code})`;
  renderSystems();
  activateSystemSubTab('keys');
  renderScopesTable();
  renderIssueScopesCheckboxes();
  await loadKeys(systemId);
}

function openDeleteSystemModal(sys) {
  if (!sys) return;
  state.pendingSystemId = sys.id;
  setElementError('delete-system-error', '');
  document.getElementById('delete-system-name').textContent = `${sys.name} (${sys.code})`;
  document.getElementById('delete-system-modal').classList.remove('hidden');
}

document.getElementById('delete-system-cancel-btn').addEventListener('click', () => {
  document.getElementById('delete-system-modal').classList.add('hidden');
  state.pendingSystemId = null;
});

document.getElementById('delete-system-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  if (!state.pendingSystemId) return;
  setElementError('delete-system-error', '');
  try {
    const deletedId = state.pendingSystemId;
    await api(`/api/admin/systems/${deletedId}`, { method: 'DELETE' });
    document.getElementById('delete-system-modal').classList.add('hidden');
    state.pendingSystemId = null;
    if (state.selectedSystemId === deletedId) {
      state.selectedSystemId = null;
      document.getElementById('key-panel').classList.add('hidden');
      document.getElementById('no-system-selected').classList.remove('hidden');
    }
    await Promise.all([loadSystems(), loadScopes()]);
  } catch (err) {
    setElementError('delete-system-error', err.message);
  }
});

function openEditSystemModal(sys) {
  if (!sys) return;
  state.pendingSystemId = sys.id;
  document.getElementById('edit-system-code').value = sys.code || '';
  document.getElementById('edit-system-name').value = sys.name || '';
  document.getElementById('edit-system-description').value = sys.description || '';
  document.getElementById('edit-system-enabled').checked = Boolean(sys.isEnabled);
  document.getElementById('edit-system-modal').classList.remove('hidden');
}

document.getElementById('edit-system-btn').addEventListener('click', () => {
  const sys = state.systems.find((s) => s.id === state.selectedSystemId);
  openEditSystemModal(sys);
});

document.getElementById('edit-system-cancel-btn').addEventListener('click', () => {
  document.getElementById('edit-system-modal').classList.add('hidden');
  state.pendingSystemId = null;
});

document.getElementById('edit-system-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  if (!state.pendingSystemId) return;
  const targetId = state.pendingSystemId;
  const code = document.getElementById('edit-system-code').value.trim();
  const name = document.getElementById('edit-system-name').value.trim();
  const description = document.getElementById('edit-system-description').value.trim();
  const isEnabled = document.getElementById('edit-system-enabled').checked;

  await api(`/api/admin/systems/${targetId}`, {
    method: 'PATCH',
    body: JSON.stringify({ code, name, description, isEnabled })
  });

  document.getElementById('edit-system-modal').classList.add('hidden');
  state.pendingSystemId = null;
  await Promise.all([loadSystems(), loadScopes()]);
  const updated = state.systems.find((s) => s.id === state.selectedSystemId);
  if (updated) {
    document.getElementById('selected-system-title').textContent = `${updated.name} (${updated.code})`;
  }
});

document.getElementById('open-create-system-modal-btn').addEventListener('click', () => {
  document.getElementById('system-form').reset();
  setElementError('create-system-error', '');
  document.getElementById('create-system-modal').classList.remove('hidden');
});

document.getElementById('create-system-cancel-btn').addEventListener('click', () => {
  document.getElementById('create-system-modal').classList.add('hidden');
});

document.getElementById('system-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  setElementError('create-system-error', '');
  const code = document.getElementById('system-code').value.trim();
  const name = document.getElementById('system-name').value.trim();
  try {
    await api('/api/admin/systems', {
      method: 'POST',
      body: JSON.stringify({ code, name, description: '' })
    });
    e.target.reset();
    document.getElementById('create-system-modal').classList.add('hidden');
    await loadSystems();
  } catch (err) {
    setElementError('create-system-error', err.message);
  }
});

async function loadScopes() {
  state.scopes = await api('/api/admin/scopes');
  renderScopesTable();
  renderIssueScopesCheckboxes();
  if (state.selectedSystemId) {
    renderKeys();
  }
}

function renderScopesTable() {
  const container = document.getElementById('scopes-table-container');
  const countEl = document.getElementById('subtab-scopes-count');
  if (!container) return;
  container.innerHTML = '';

  const rows = state.selectedSystemId
    ? state.scopes.filter((s) => s.systemId === state.selectedSystemId)
    : [];

  if (countEl) {
    countEl.textContent = String(rows.length);
  }

  if (rows.length === 0) {
    container.innerHTML = '<p class="muted">此系統目前尚無 Scope，請點擊右上角「新增 Scope」。</p>';
    return;
  }

  const table = document.createElement('table');
  table.innerHTML = `
    <thead>
      <tr><th>名稱</th><th>說明</th><th>狀態</th><th>操作</th></tr>
    </thead>
    <tbody></tbody>
  `;
  const tbody = table.querySelector('tbody');

  for (const s of rows) {
    const tr = document.createElement('tr');
    tr.dataset.testid = `scope-row-${s.name}`;
    tr.innerHTML = `
      <td><code>${escapeHtml(s.name)}</code></td>
      <td>${escapeHtml(s.description || '')}</td>
      <td><span class="badge ${s.isEnabled ? 'Active' : 'Revoked'}">${s.isEnabled ? '啟用' : '停用'}</span></td>
      <td>
        <div class="actions-bar" style="margin-top: 0;">
          <button class="btn secondary small" data-testid="edit-scope-btn" type="button">編輯</button>
          <button class="btn secondary small" data-testid="toggle-scope-btn" type="button">${s.isEnabled ? '停用' : '啟用'}</button>
          <button class="btn danger small" data-testid="delete-scope-btn" type="button">刪除</button>
        </div>
      </td>
    `;
    tr.querySelector('[data-testid="edit-scope-btn"]').addEventListener('click', () => openEditScopeModal(s));
    tr.querySelector('[data-testid="toggle-scope-btn"]').addEventListener('click', async () => {
      await api(`/api/admin/scopes/${s.id}`, {
        method: 'PATCH',
        body: JSON.stringify({ isEnabled: !s.isEnabled })
      });
      await Promise.all([loadScopes(), state.selectedSystemId ? loadKeys(state.selectedSystemId) : Promise.resolve()]);
    });
    tr.querySelector('[data-testid="delete-scope-btn"]').addEventListener('click', () => openDeleteScopeModal(s));
    tbody.appendChild(tr);
  }

  container.appendChild(table);
}

function openEditScopeModal(scope) {
  state.pendingScopeId = scope.id;
  document.getElementById('edit-scope-name').value = scope.name || '';
  document.getElementById('edit-scope-description').value = scope.description || '';
  document.getElementById('edit-scope-enabled').checked = Boolean(scope.isEnabled);
  document.getElementById('edit-scope-modal').classList.remove('hidden');
}

document.getElementById('edit-scope-cancel-btn').addEventListener('click', () => {
  document.getElementById('edit-scope-modal').classList.add('hidden');
  state.pendingScopeId = null;
});

document.getElementById('edit-scope-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  if (!state.pendingScopeId) return;
  const scopeId = state.pendingScopeId;
  const name = document.getElementById('edit-scope-name').value.trim();
  const description = document.getElementById('edit-scope-description').value.trim();
  const isEnabled = document.getElementById('edit-scope-enabled').checked;
  document.getElementById('edit-scope-modal').classList.add('hidden');
  state.pendingScopeId = null;

  await api(`/api/admin/scopes/${scopeId}`, {
    method: 'PATCH',
    body: JSON.stringify({ name, description, isEnabled })
  });
  await Promise.all([loadScopes(), state.selectedSystemId ? loadKeys(state.selectedSystemId) : Promise.resolve()]);
});

function openDeleteScopeModal(scope) {
  state.pendingScopeId = scope.id;
  document.getElementById('delete-scope-name').textContent = `${scope.name} (${scope.systemName})`;
  document.getElementById('delete-scope-modal').classList.remove('hidden');
}

document.getElementById('delete-scope-cancel-btn').addEventListener('click', () => {
  document.getElementById('delete-scope-modal').classList.add('hidden');
  state.pendingScopeId = null;
});

document.getElementById('delete-scope-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  if (!state.pendingScopeId) return;
  const scopeId = state.pendingScopeId;
  document.getElementById('delete-scope-modal').classList.add('hidden');
  state.pendingScopeId = null;

  await api(`/api/admin/scopes/${scopeId}`, { method: 'DELETE' });
  await Promise.all([loadScopes(), state.selectedSystemId ? loadKeys(state.selectedSystemId) : Promise.resolve()]);
});

function renderIssueScopesCheckboxes(selectedIds = new Set()) {
  const box = document.getElementById('issue-scopes-box');
  box.innerHTML = '';
  const available = state.scopes.filter((x) => x.isEnabled && x.systemId === state.selectedSystemId);
  if (available.length === 0) {
    box.innerHTML = '<span class="muted">此系統尚未建立可用的 Scope</span>';
    return;
  }
  for (const s of available) {
    const label = document.createElement('label');
    label.className = 'checkbox-item';
    const checkedAttr = selectedIds.has(s.id) ? 'checked' : '';
    label.innerHTML = `
      <input type="checkbox" value="${s.id}" ${checkedAttr} data-testid="scope-checkbox-${escapeHtml(s.name)}" />
      <span>${escapeHtml(s.name)}</span>
    `;
    box.appendChild(label);
  }
}

document.getElementById('open-create-scope-modal-btn').addEventListener('click', () => {
  if (!state.selectedSystemId) return;
  const sys = state.systems.find((s) => s.id === state.selectedSystemId);
  const targetLabel = document.getElementById('scope-target-system');
  if (targetLabel && sys) {
    targetLabel.textContent = `所屬系統：${sys.name} (${sys.code})`;
  }
  document.getElementById('scope-name').value = '';
  document.getElementById('scope-description').value = '';
  document.getElementById('create-scope-modal').classList.remove('hidden');
});

document.getElementById('create-scope-cancel-btn').addEventListener('click', () => {
  document.getElementById('create-scope-modal').classList.add('hidden');
});

document.getElementById('scope-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  const systemId = state.selectedSystemId;
  if (!systemId) return;
  const name = document.getElementById('scope-name').value.trim();
  const description = document.getElementById('scope-description').value.trim();
  await api('/api/admin/scopes', {
    method: 'POST',
    body: JSON.stringify({ systemId, name, description })
  });
  document.getElementById('create-scope-modal').classList.add('hidden');
  document.getElementById('scope-name').value = '';
  document.getElementById('scope-description').value = '';
  await Promise.all([loadScopes(), loadKeys(systemId)]);
});

function updateAlgorithmUi(algorithm) {
  const asymBox = document.getElementById('asymmetric-mode-box');
  if (algorithm === 'HMAC-SHA256') {
    asymBox.classList.add('hidden');
  } else {
    asymBox.classList.remove('hidden');
  }
}

document.getElementById('key-algorithm').addEventListener('change', (e) => {
  updateAlgorithmUi(e.target.value);
});

document.querySelectorAll('input[name="asym-source"]').forEach((radio) => {
  radio.addEventListener('change', () => {
    const isUpload = document.querySelector('input[name="asym-source"]:checked').value === 'upload';
    const pemBox = document.getElementById('public-pem-input-box');
    const pemInput = document.getElementById('key-public-pem');
    const hint = document.getElementById('asym-mode-hint');

    if (isUpload) {
      pemBox.classList.remove('hidden');
      pemInput.required = true;
      hint.textContent = '呼叫端自行保留私鑰，僅將 SPKI 公鑰 PEM 貼入下方，本系統不會接觸私鑰。';
    } else {
      pemBox.classList.add('hidden');
      pemInput.required = false;
      pemInput.value = '';
      hint.textContent = '本系統將產生公私鑰對，僅儲存公鑰於資料庫，並提供一次性私鑰給呼叫端簽章。';
    }
  });
});

function updateRotateGraceHint() {
  const hintEl = document.getElementById('rotate-grace-hint');
  if (!hintEl) return;
  const seconds = Math.max(0, Number(document.getElementById('rotate-grace-seconds').value || 0));
  if (seconds === 0) {
    hintEl.textContent = '目前設定：立即失效';
    return;
  }
  const days = Math.floor(seconds / 86400);
  const hours = Math.floor((seconds % 86400) / 3600);
  const mins = Math.floor((seconds % 3600) / 60);
  const parts = [];
  if (days > 0) parts.push(`${days} 天`);
  if (hours > 0) parts.push(`${hours} 小時`);
  if (mins > 0) parts.push(`${mins} 分鐘`);
  const rem = seconds % 60;
  if (rem > 0 || parts.length === 0) parts.push(`${rem} 秒`);
  hintEl.textContent = `換算時間：${parts.join(' ')}`;
}

document.getElementById('rotate-grace-seconds').addEventListener('input', updateRotateGraceHint);

function openKeyModal(rotateTarget = null) {
  if (!state.selectedSystemId) return;
  const isRotate = Boolean(rotateTarget);
  state.rotateKeyId = isRotate ? rotateTarget.keyId : null;

  const targetSystem = state.systems.find((s) => s.id === state.selectedSystemId);
  const systemLabel = targetSystem ? `${targetSystem.name} (${targetSystem.code})` : '';

  document.getElementById('issue-key-modal-title').textContent = isRotate
    ? `重發 Key（Rotate）：${rotateTarget.keyId}`
    : (systemLabel ? `頒發新 Key — ${systemLabel}` : '頒發新 Key');
  const targetSystemEl = document.getElementById('issue-key-target-system');
  if (targetSystemEl) {
    targetSystemEl.textContent = systemLabel ? `授權對象系統：${systemLabel}` : '';
  }
  document.getElementById('issue-key-submit-btn').textContent = isRotate ? '確認重發' : '頒發 Key';

  document.getElementById('key-owner').value = isRotate ? (rotateTarget.owner || '') : '';
  document.getElementById('key-contact').value = isRotate ? (rotateTarget.contact || '') : '';

  const algSelect = document.getElementById('key-algorithm');
  algSelect.value = isRotate ? rotateTarget.algorithm : 'HMAC-SHA256';
  algSelect.disabled = isRotate;
  updateAlgorithmUi(algSelect.value);

  const graceBox = document.getElementById('rotate-grace-box');
  const graceInput = document.getElementById('rotate-grace-seconds');
  if (isRotate) {
    graceBox.classList.remove('hidden');
    graceInput.value = '86400';
    updateRotateGraceHint();
    graceInput.required = true;
  } else {
    graceBox.classList.add('hidden');
    graceInput.required = false;
  }

  document.querySelector('input[name="asym-source"][value="generate"]').checked = true;
  document.getElementById('public-pem-input-box').classList.add('hidden');
  document.getElementById('key-public-pem').required = false;
  document.getElementById('key-public-pem').value = '';

  const preselectedIds = isRotate
    ? new Set((rotateTarget.scopes || []).map((s) => s.id))
    : new Set();
  renderIssueScopesCheckboxes(preselectedIds);
  document.getElementById('issue-key-modal').classList.remove('hidden');
}

document.getElementById('open-issue-key-modal-btn').addEventListener('click', () => openKeyModal(null));

document.getElementById('issue-key-cancel-btn').addEventListener('click', () => {
  document.getElementById('issue-key-modal').classList.add('hidden');
  state.rotateKeyId = null;
});

document.getElementById('issue-key-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  if (!state.selectedSystemId) return;

  const algorithm = document.getElementById('key-algorithm').value;
  const owner = document.getElementById('key-owner').value.trim() || null;
  const contact = document.getElementById('key-contact').value.trim() || null;
  const isUpload = algorithm !== 'HMAC-SHA256'
    && document.querySelector('input[name="asym-source"]:checked').value === 'upload';
  const publicKeyPem = isUpload
    ? (document.getElementById('key-public-pem').value.trim() || null)
    : null;
  const scopeIds = Array.from(document.querySelectorAll('#issue-scopes-box input:checked')).map((el) => el.value);

  let result;
  if (state.rotateKeyId) {
    const gracePeriodSeconds = parseInt(document.getElementById('rotate-grace-seconds').value, 10) || 0;
    result = await api(`/api/admin/keys/${state.rotateKeyId}/rotate`, {
      method: 'POST',
      body: JSON.stringify({ gracePeriodSeconds, publicKeyPem, scopeIds, owner, contact })
    });
    state.rotateKeyId = null;
  } else {
    result = await api(`/api/admin/systems/${state.selectedSystemId}/keys`, {
      method: 'POST',
      body: JSON.stringify({ algorithm, scopeIds, publicKeyPem, owner, contact })
    });
  }

  document.getElementById('issue-key-modal').classList.add('hidden');

  if (result.secret || result.privateKeyPem) {
    showOneTimeModal(result.secret || result.privateKeyPem, Boolean(result.privateKeyPem), result.keyId);
  }
  await Promise.all([loadKeys(state.selectedSystemId), loadSystems()]);
});

async function loadKeys(systemId) {
  state.keys = await api(`/api/admin/systems/${systemId}/keys`);
  renderKeys();
}

function renderKeys() {
  const container = document.getElementById('keys-list');
  const countEl = document.getElementById('subtab-keys-count');
  if (countEl) {
    countEl.textContent = String(state.keys.length);
  }
  container.innerHTML = '';
  const systemScopes = state.scopes.filter((x) => x.isEnabled && x.systemId === state.selectedSystemId);

  for (const k of state.keys) {
    const div = document.createElement('div');
    div.className = 'list-item';
    div.dataset.testid = 'key-row';
    const currentIds = new Set((k.scopes || []).map((s) => s.id));
    const hintText = k.secretHint || (k.hasPublicKey ? 'Public Key PEM 已設定' : '');
    const isRevoked = k.status === 'Revoked';

    div.innerHTML = `
      <div class="row-between">
        <code>${escapeHtml(k.keyId)}</code>
        <span class="badge ${k.status}" data-testid="key-status">${escapeHtml(k.status)}</span>
      </div>
      <div class="muted">演算法: ${escapeHtml(k.algorithm)} · 憑證: <span data-testid="key-hint">${escapeHtml(hintText)}</span></div>
      ${(k.owner || k.contact) ? `<div class="muted" data-testid="key-owner-contact">${k.owner ? `使用對象: ${escapeHtml(k.owner)}` : ''}${k.owner && k.contact ? ' · ' : ''}${k.contact ? `聯繫方式: ${escapeHtml(k.contact)}` : ''}</div>` : ''}
      <div class="field" style="margin-top: 8px; margin-bottom: 4px;">
        <div class="row-between">
          <span class="muted">Scopes：</span>
          ${!isRevoked && systemScopes.length > 0 ? `<button class="btn primary small" data-testid="save-key-scopes-btn" type="button" disabled>儲存 Scopes</button>` : ''}
        </div>
        <div class="checkbox-group" data-testid="key-scopes-inline" style="margin-top: 4px;"></div>
      </div>
      <div class="actions-bar">
        <button class="btn secondary small" data-testid="edit-key-btn" type="button">編輯</button>
        ${!isRevoked ? `
          <button class="btn secondary small" data-testid="rotate-key-btn" type="button">重發 (Rotate)</button>
          <button class="btn danger small" data-testid="revoke-key-btn" type="button">註銷 (Revoke)</button>
        ` : `
          <button class="btn primary small" data-testid="activate-key-btn" type="button">恢復啟用 (Activate)</button>
        `}
        <button class="btn danger small" data-testid="delete-key-btn" type="button">刪除 (Delete)</button>
      </div>
    `;

    const scopesBox = div.querySelector('[data-testid="key-scopes-inline"]');
    const saveScopesBtn = div.querySelector('[data-testid="save-key-scopes-btn"]');
    if (systemScopes.length === 0) {
      scopesBox.innerHTML = '<span class="muted">（此系統尚未建立可用的 Scope）</span>';
    } else {
      const updateSaveButtonState = () => {
        if (!saveScopesBtn) return;
        const checkedIds = new Set(Array.from(scopesBox.querySelectorAll('input:checked')).map((el) => el.value));
        const hasChanges = checkedIds.size !== currentIds.size
          || Array.from(checkedIds).some((id) => !currentIds.has(id));
        saveScopesBtn.disabled = !hasChanges;
      };

      for (const s of systemScopes) {
        const label = document.createElement('label');
        label.className = 'checkbox-item';
        const checkedAttr = currentIds.has(s.id) ? 'checked' : '';
        const disabledAttr = isRevoked ? 'disabled' : '';
        label.innerHTML = `
          <input type="checkbox" value="${s.id}" ${checkedAttr} ${disabledAttr} />
          <span>${escapeHtml(s.name)}</span>
        `;
        if (!isRevoked) {
          label.querySelector('input').addEventListener('change', updateSaveButtonState);
        }
        scopesBox.appendChild(label);
      }

      if (saveScopesBtn) {
        saveScopesBtn.addEventListener('click', async () => {
          const scopeIds = Array.from(scopesBox.querySelectorAll('input:checked')).map((el) => el.value);
          saveScopesBtn.disabled = true;
          await api(`/api/admin/keys/${k.keyId}/scopes`, {
            method: 'PUT',
            body: JSON.stringify({ scopeIds })
          });
          await loadKeys(state.selectedSystemId);
        });
      }
    }

    const editBtn = div.querySelector('[data-testid="edit-key-btn"]');
    if (editBtn) {
      editBtn.addEventListener('click', () => openEditKeyModal(k));
    }

    const rotateBtn = div.querySelector('[data-testid="rotate-key-btn"]');
    if (rotateBtn) {
      rotateBtn.addEventListener('click', () => openKeyModal(k));
    }

    const revokeBtn = div.querySelector('[data-testid="revoke-key-btn"]');
    if (revokeBtn) {
      revokeBtn.addEventListener('click', () => openRevokeModal(k.keyId));
    }

    const activateBtn = div.querySelector('[data-testid="activate-key-btn"]');
    if (activateBtn) {
      activateBtn.addEventListener('click', async () => {
        const res = await api(`/api/admin/keys/${k.keyId}/activate`, { method: 'POST' });
        await loadKeys(state.selectedSystemId);
        document.getElementById('activate-result-key-id').textContent = res.keyId;
        document.getElementById('copy-activate-key-id-btn').textContent = '複製 KeyId';

        const descEl = document.getElementById('activate-result-desc');
        const credBox = document.getElementById('activate-result-cred-box');
        const credLabel = document.getElementById('activate-result-cred-label');
        const credValue = document.getElementById('activate-result-cred-value');
        const copyCredBtn = document.getElementById('copy-activate-cred-btn');

        if (res.secret) {
          descEl.textContent = '此為 HMAC-SHA256 對稱式 Secret，本次顯示已寫入稽核紀錄（KeySecretRevealed）。';
          credLabel.textContent = 'Secret（明文）';
          credValue.textContent = res.secret;
          copyCredBtn.textContent = '複製 Secret';
          credBox.classList.remove('hidden');
          copyCredBtn.classList.remove('hidden');
        } else if (res.publicKeyPem) {
          descEl.textContent = '此為非對稱式金鑰，系統僅儲存公鑰不儲存私鑰；若呼叫端遺失私鑰，請改用「重發 (Rotate)」。';
          credLabel.textContent = 'Public Key PEM（公鑰）';
          credValue.textContent = res.publicKeyPem;
          copyCredBtn.textContent = '複製公鑰';
          credBox.classList.remove('hidden');
          copyCredBtn.classList.remove('hidden');
        } else {
          descEl.textContent = '此 Key 已恢復啟用。';
          credValue.textContent = '';
          credBox.classList.add('hidden');
          copyCredBtn.classList.add('hidden');
        }

        document.getElementById('activate-result-modal').classList.remove('hidden');
      });
    }

    div.querySelector('[data-testid="delete-key-btn"]')
      .addEventListener('click', () => openDeleteModal(k.keyId));

    container.appendChild(div);
  }
}

function openEditScopesModal(keyItem) {
  state.pendingKeyId = keyItem.keyId;
  document.getElementById('edit-scopes-key-id').textContent = keyItem.keyId;
  const box = document.getElementById('edit-scopes-box');
  box.innerHTML = '';

  const currentIds = new Set((keyItem.scopes || []).map((s) => s.id));
  const available = state.scopes.filter((x) => x.isEnabled && x.systemId === state.selectedSystemId);
  if (available.length === 0) {
    box.innerHTML = '<span class="muted">此系統尚未建立可用的 Scope</span>';
  } else {
    for (const s of available) {
      const label = document.createElement('label');
      label.className = 'checkbox-item';
      const checkedAttr = currentIds.has(s.id) ? 'checked' : '';
      label.innerHTML = `
        <input type="checkbox" value="${s.id}" ${checkedAttr} data-testid="edit-scope-checkbox-${escapeHtml(s.name)}" />
        <span>${escapeHtml(s.name)}</span>
      `;
      box.appendChild(label);
    }
  }

  document.getElementById('edit-scopes-modal').classList.remove('hidden');
}

document.getElementById('edit-scopes-cancel-btn').addEventListener('click', () => {
  document.getElementById('edit-scopes-modal').classList.add('hidden');
  state.pendingKeyId = null;
});

document.getElementById('edit-scopes-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  if (!state.pendingKeyId) return;
  const keyId = state.pendingKeyId;
  const scopeIds = Array.from(document.querySelectorAll('#edit-scopes-box input:checked')).map((el) => el.value);
  document.getElementById('edit-scopes-modal').classList.add('hidden');
  state.pendingKeyId = null;

  await api(`/api/admin/keys/${keyId}/scopes`, {
    method: 'PUT',
    body: JSON.stringify({ scopeIds })
  });
  await loadKeys(state.selectedSystemId);
});



function openEditKeyModal(key) {
  state.pendingKeyId = key.keyId;
  setElementError('edit-key-error', '');
  document.getElementById('edit-key-id').textContent = key.keyId;
  document.getElementById('edit-key-owner').value = key.owner || '';
  document.getElementById('edit-key-contact').value = key.contact || '';
  document.getElementById('edit-key-modal').classList.remove('hidden');
}

document.getElementById('edit-key-cancel-btn').addEventListener('click', () => {
  document.getElementById('edit-key-modal').classList.add('hidden');
  state.pendingKeyId = null;
});

document.getElementById('edit-key-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  if (!state.pendingKeyId) return;
  const keyId = state.pendingKeyId;
  const owner = document.getElementById('edit-key-owner').value.trim() || null;
  const contact = document.getElementById('edit-key-contact').value.trim() || null;
  try {
    setElementError('edit-key-error', '');
    await api(`/api/admin/keys/${keyId}`, {
      method: 'PATCH',
      body: JSON.stringify({ owner, contact })
    });
    document.getElementById('edit-key-modal').classList.add('hidden');
    state.pendingKeyId = null;
    await loadKeys(state.selectedSystemId);
  } catch (err) {
    setElementError('edit-key-error', err.message);
  }
});

function openRevokeModal(keyId) {
  state.pendingKeyId = keyId;
  document.getElementById('revoke-reason').value = 'Revoked by admin';
  document.getElementById('revoke-modal').classList.remove('hidden');
}

document.getElementById('copy-activate-key-id-btn').addEventListener('click', async (e) => {
  const keyId = document.getElementById('activate-result-key-id').textContent;
  await navigator.clipboard.writeText(keyId);
  e.currentTarget.textContent = '已複製';
});

document.getElementById('copy-activate-cred-btn').addEventListener('click', async (e) => {
  const val = document.getElementById('activate-result-cred-value').textContent;
  await navigator.clipboard.writeText(val);
  e.currentTarget.textContent = '已複製';
});

document.getElementById('close-activate-result-modal-btn').addEventListener('click', () => {
  document.getElementById('activate-result-cred-value').textContent = '';
  document.getElementById('activate-result-modal').classList.add('hidden');
});

document.getElementById('revoke-cancel-btn').addEventListener('click', () => {
  document.getElementById('revoke-modal').classList.add('hidden');
  state.pendingKeyId = null;
});

document.getElementById('revoke-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  if (!state.pendingKeyId) return;
  const keyId = state.pendingKeyId;
  const reason = document.getElementById('revoke-reason').value.trim() || 'Revoked by admin';
  document.getElementById('revoke-modal').classList.add('hidden');
  state.pendingKeyId = null;

  await api(`/api/admin/keys/${keyId}/revoke`, {
    method: 'POST',
    body: JSON.stringify({ reason })
  });
  await loadKeys(state.selectedSystemId);
});

function openDeleteModal(keyId) {
  state.pendingKeyId = keyId;
  document.getElementById('delete-key-id').textContent = keyId;
  document.getElementById('delete-modal').classList.remove('hidden');
}

document.getElementById('delete-cancel-btn').addEventListener('click', () => {
  document.getElementById('delete-modal').classList.add('hidden');
  state.pendingKeyId = null;
});

document.getElementById('delete-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  if (!state.pendingKeyId) return;
  const keyId = state.pendingKeyId;
  document.getElementById('delete-modal').classList.add('hidden');
  state.pendingKeyId = null;

  await api(`/api/admin/keys/${keyId}`, { method: 'DELETE' });
  await Promise.all([loadKeys(state.selectedSystemId), loadSystems()]);
});

function showOneTimeModal(value, isPem, keyId) {
  const modal = document.getElementById('one-time-modal');
  const titleEl = document.getElementById('one-time-title');
  const descEl = document.getElementById('one-time-desc');
  const labelEl = document.getElementById('one-time-value-label');
  const keyIdEl = document.getElementById('one-time-key-id');
  const valEl = document.getElementById('one-time-value');
  const dlBtn = document.getElementById('download-pem-btn');

  keyIdEl.textContent = keyId;
  valEl.textContent = value;

  if (isPem) {
    titleEl.textContent = '一次性憑證：呼叫端簽章用私鑰（請立即保存）';
    descEl.textContent = '此私鑰僅顯示這一次，請將 KeyId 與私鑰交給呼叫端用於簽章；Server 端僅保留對應公鑰用於驗章。';
    labelEl.textContent = 'Private Key PEM（呼叫端簽章用）';
    dlBtn.classList.remove('hidden');
    dlBtn.onclick = () => {
      const blob = new Blob([value], { type: 'application/x-pem-file' });
      const a = document.createElement('a');
      a.href = URL.createObjectURL(blob);
      a.download = `${keyId}-private.pem`;
      a.click();
    };
  } else {
    titleEl.textContent = '一次性憑證：HMAC Secret（請立即保存）';
    descEl.textContent = '此明文 Secret 僅顯示這一次，請將 KeyId 與 Secret 交給呼叫端用於計算 HMAC-SHA256 簽章。';
    labelEl.textContent = 'HMAC Secret';
    dlBtn.classList.add('hidden');
  }

  modal.classList.remove('hidden');
}

document.getElementById('copy-key-id-btn').addEventListener('click', async () => {
  const text = document.getElementById('one-time-key-id').textContent;
  await navigator.clipboard.writeText(text);
});

document.getElementById('copy-cred-btn').addEventListener('click', async () => {
  const text = document.getElementById('one-time-value').textContent;
  await navigator.clipboard.writeText(text);
});

document.getElementById('close-modal-btn').addEventListener('click', () => {
  document.getElementById('one-time-modal').classList.add('hidden');
});

document.getElementById('refresh-audit-btn').addEventListener('click', () => loadAuditLogs(null, 'next'));

document.getElementById('audit-action-filter').addEventListener('change', () => loadAuditLogs(null, 'next'));

document.getElementById('audit-page-size').addEventListener('change', (e) => {
  state.auditPageSize = parseInt(e.target.value, 10) || 20;
  loadAuditLogs(null, 'next');
});

document.getElementById('audit-prev-btn').addEventListener('click', () => {
  if (state.auditHasPrev && state.auditPrevCursor) {
    loadAuditLogs(state.auditPrevCursor, 'prev');
  }
});

document.getElementById('audit-next-btn').addEventListener('click', () => {
  if (state.auditHasNext && state.auditNextCursor) {
    loadAuditLogs(state.auditNextCursor, 'next');
  }
});

async function loadAuditLogs(cursor = null, direction = 'next') {
  const action = document.getElementById('audit-action-filter').value;
  const params = new URLSearchParams({
    pageSize: String(state.auditPageSize),
    direction
  });
  if (cursor) {
    params.set('cursor', cursor);
  }
  if (action) {
    params.set('action', action);
  }

  const res = await api(`/api/admin/audit-logs?${params.toString()}`);
  state.auditHasPrev = Boolean(res.hasPrev);
  state.auditPrevCursor = res.prevCursor || null;
  state.auditHasNext = Boolean(res.hasNext);
  state.auditNextCursor = res.nextCursor || null;

  const tbody = document.getElementById('audit-table-body');
  tbody.innerHTML = '';
  for (const log of res.items) {
    const tr = document.createElement('tr');
    tr.innerHTML = `
      <td>${new Date(log.createdAt).toLocaleString()}</td>
      <td><code>${escapeHtml(log.action)}</code></td>
      <td>${escapeHtml(log.targetType)}: ${escapeHtml(log.targetId)}</td>
      <td>${escapeHtml(log.actor)}</td>
      <td><code>${escapeHtml(log.detailJson)}</code></td>
    `;
    tbody.appendChild(tr);
  }

  document.getElementById('audit-page-info').textContent =
    `本頁 ${res.items.length} 筆（雙向 Cursor 分頁）`;
  document.getElementById('audit-prev-btn').disabled = !state.auditHasPrev;
  document.getElementById('audit-next-btn').disabled = !state.auditHasNext;
}

// ---------- 帳號管理（Admin） ----------
function setElementError(elementId, message) {
  const el = document.getElementById(elementId);
  if (!el) return;
  if (message) {
    el.textContent = message;
    el.classList.remove('hidden');
  } else {
    el.textContent = '';
    el.classList.add('hidden');
  }
}

function setAccountsError(message) {
  setElementError('accounts-error', message);
}

async function loadAccounts() {
  if (!isSuperAdmin()) return;
  setAccountsError('');
  state.accounts = await api('/api/admin/accounts');
  renderAccounts();
}

function renderAccounts() {
  const tbody = document.getElementById('accounts-table-body');
  if (!tbody) return;
  tbody.innerHTML = '';

  for (const acc of state.accounts) {
    const tr = document.createElement('tr');
    tr.dataset.testid = `account-row-${acc.username}`;
    const isSelf = acc.username === state.currentUser?.username;
    const statusBadge = acc.isEnabled
      ? '<span class="badge Active">啟用</span>'
      : '<span class="badge Revoked">停用</span>';
    const roleBadge = `<span class="badge">${escapeHtml(acc.role)}</span>`;
    const toggleLabel = acc.isEnabled ? '停用' : '啟用';
    let expiryBadge;
    if (acc.mustChangePassword) {
      expiryBadge = '<span class="badge Revoked">待變更密碼</span>';
    } else if (acc.passwordExpired) {
      expiryBadge = '<span class="badge Revoked">已過期</span>';
    } else if (acc.passwordExpiryWarning) {
      expiryBadge = `<span class="badge">${acc.daysUntilPasswordExpiry} 天後到期</span>`;
    } else {
      expiryBadge = `<span>${acc.daysUntilPasswordExpiry} 天</span>`;
    }

    tr.innerHTML = `
      <td><code>${escapeHtml(acc.username)}</code></td>
      <td>${escapeHtml(acc.displayName)}</td>
      <td>${roleBadge}</td>
      <td>${statusBadge}</td>
      <td>${expiryBadge}</td>
      <td>${new Date(acc.createdAt).toLocaleString()}</td>
      <td>
        <div class="actions-bar" style="margin-top: 0;">
          <button class="btn secondary small" data-action="edit" data-id="${acc.id}" data-testid="edit-account-btn-${escapeHtml(acc.username)}" type="button">編輯</button>
          <button class="btn secondary small" data-action="reset-pwd" data-id="${acc.id}" data-testid="reset-password-btn-${escapeHtml(acc.username)}" type="button">重設密碼</button>
          <button class="btn ${acc.isEnabled ? 'danger' : 'secondary'} small" data-action="toggle" data-id="${acc.id}" data-testid="toggle-account-btn-${escapeHtml(acc.username)}" type="button" ${isSelf ? 'disabled' : ''}>${toggleLabel}</button>
        </div>
      </td>
    `;

    tr.querySelector('[data-action="edit"]').addEventListener('click', () => openEditAccountModal(acc));
    tr.querySelector('[data-action="reset-pwd"]').addEventListener('click', () => openResetPasswordModal(acc));
    tr.querySelector('[data-action="toggle"]').addEventListener('click', async () => {
      try {
        await api(`/api/admin/accounts/${acc.id}`, {
          method: 'PATCH',
          body: JSON.stringify({ isEnabled: !acc.isEnabled })
        });
        await loadAccounts();
      } catch (err) {
        setAccountsError(err.message);
      }
    });

    tbody.appendChild(tr);
  }
}

document.getElementById('open-create-account-modal-btn').addEventListener('click', () => {
  document.getElementById('create-account-form').reset();
  setElementError('create-account-error', '');
  document.getElementById('create-account-modal').classList.remove('hidden');
});

document.getElementById('create-account-cancel-btn').addEventListener('click', () => {
  document.getElementById('create-account-modal').classList.add('hidden');
});

function showTempPasswordModal(title, username, tempPassword) {
  document.getElementById('temp-password-title').textContent = title;
  document.getElementById('temp-password-username').textContent = username;
  document.getElementById('temp-password-value').textContent = tempPassword;
  document.getElementById('temp-password-modal').classList.remove('hidden');
}

document.getElementById('copy-temp-password-btn').addEventListener('click', async () => {
  const text = document.getElementById('temp-password-value').textContent;
  await navigator.clipboard.writeText(text);
});

document.getElementById('close-temp-password-modal-btn').addEventListener('click', () => {
  document.getElementById('temp-password-value').textContent = '';
  document.getElementById('temp-password-modal').classList.add('hidden');
});

document.getElementById('create-account-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  setElementError('create-account-error', '');
  try {
    const created = await api('/api/admin/accounts', {
      method: 'POST',
      body: JSON.stringify({
        username: document.getElementById('account-username').value.trim(),
        displayName: document.getElementById('account-display-name').value.trim(),
        role: document.getElementById('account-role').value
      })
    });
    document.getElementById('create-account-modal').classList.add('hidden');
    await loadAccounts();
    showTempPasswordModal('帳號已建立 — 一次性臨時密碼', created.username, created.temporaryPassword);
  } catch (err) {
    setElementError('create-account-error', err.message);
  }
});

function openEditAccountModal(acc) {
  state.pendingAccountId = acc.id;
  setElementError('edit-account-error', '');
  document.getElementById('edit-account-username').textContent = acc.username;
  document.getElementById('edit-account-display-name').value = acc.displayName;
  document.getElementById('edit-account-role').value = acc.role;
  const isSelf = acc.username === state.currentUser?.username;
  document.getElementById('edit-account-role').disabled = isSelf;
  document.getElementById('edit-account-modal').classList.remove('hidden');
}

document.getElementById('edit-account-cancel-btn').addEventListener('click', () => {
  document.getElementById('edit-account-modal').classList.add('hidden');
  state.pendingAccountId = null;
});

document.getElementById('edit-account-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  if (!state.pendingAccountId) return;
  setElementError('edit-account-error', '');
  try {
    const roleSelect = document.getElementById('edit-account-role');
    await api(`/api/admin/accounts/${state.pendingAccountId}`, {
      method: 'PATCH',
      body: JSON.stringify({
        displayName: document.getElementById('edit-account-display-name').value.trim(),
        role: roleSelect.disabled ? undefined : roleSelect.value
      })
    });
    document.getElementById('edit-account-modal').classList.add('hidden');
    state.pendingAccountId = null;
    await loadAccounts();
  } catch (err) {
    setElementError('edit-account-error', err.message);
  }
});

function openResetPasswordModal(acc) {
  state.pendingAccountId = acc.id;
  setElementError('reset-password-error', '');
  document.getElementById('reset-password-username').textContent = acc.username;
  document.getElementById('reset-password-modal').classList.remove('hidden');
}

document.getElementById('reset-password-cancel-btn').addEventListener('click', () => {
  document.getElementById('reset-password-modal').classList.add('hidden');
  state.pendingAccountId = null;
});

document.getElementById('reset-password-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  if (!state.pendingAccountId) return;
  setElementError('reset-password-error', '');
  try {
    const res = await api(`/api/admin/accounts/${state.pendingAccountId}/reset-password`, {
      method: 'POST'
    });
    document.getElementById('reset-password-modal').classList.add('hidden');
    state.pendingAccountId = null;
    await loadAccounts();
    showTempPasswordModal('密碼已重設 — 一次性臨時密碼', res.username, res.temporaryPassword);
  } catch (err) {
    setElementError('reset-password-error', err.message);
  }
});

function escapeHtml(str) {
  return String(str ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

init();
