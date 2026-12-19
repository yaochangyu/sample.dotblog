const state = {
  systems: [],
  scopes: [],
  selectedSystemId: null,
  keys: [],
  pendingKeyId: null,
  pendingScopeId: null,
  pendingSystemId: null,
  rotateKeyId: null,
  auditPageSize: 20,
  auditCursorStack: [null],
  auditNextCursor: null,
  auditHasNext: false
};

async function api(url, options = {}) {
  const res = await fetch(url, {
    credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json', ...(options.headers || {}) },
    ...options
  });
  if (res.status === 401 && !url.includes('/api/admin/auth/login')) {
    showLogin();
    throw new Error('Unauthorized');
  }
  if (!res.ok) {
    const err = await res.json().catch(() => ({}));
    throw new Error(err.error || `HTTP ${res.status}`);
  }
  const text = await res.text();
  return text ? JSON.parse(text) : null;
}

function showLogin() {
  document.getElementById('login-section').classList.remove('hidden');
  document.getElementById('admin-workspace').classList.add('hidden');
  document.getElementById('user-controls').classList.add('hidden');
}

function showWorkspace(username) {
  document.getElementById('login-section').classList.add('hidden');
  document.getElementById('admin-workspace').classList.remove('hidden');
  document.getElementById('user-controls').classList.remove('hidden');
  document.getElementById('current-user').textContent = username;
}

async function init() {
  try {
    const me = await api('/api/admin/auth/me');
    showWorkspace(me.username);
    await Promise.all([loadSystems(), loadScopes()]);
  } catch {
    showLogin();
  }
}

document.getElementById('login-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  const errEl = document.getElementById('login-error');
  errEl.classList.add('hidden');
  try {
    const username = document.getElementById('login-username').value;
    const password = document.getElementById('login-password').value;
    const res = await api('/api/admin/auth/login', {
      method: 'POST',
      body: JSON.stringify({ username, password })
    });
    showWorkspace(res.username);
    await Promise.all([loadSystems(), loadScopes()]);
  } catch (err) {
    errEl.textContent = '帳號或密碼錯誤';
    errEl.classList.remove('hidden');
  }
});

document.getElementById('logout-btn').addEventListener('click', async () => {
  await api('/api/admin/auth/logout', { method: 'POST' });
  showLogin();
});

document.querySelectorAll('.tab').forEach((btn) => {
  btn.addEventListener('click', async () => {
    document.querySelectorAll('.tab').forEach((b) => b.classList.remove('active'));
    btn.classList.add('active');
    const tab = btn.dataset.tab;
    document.querySelectorAll('.panel').forEach((p) => p.classList.add('hidden'));
    document.getElementById(`panel-${tab}`).classList.remove('hidden');
    if (tab === 'audit') await loadAuditLogs();
    if (tab === 'scopes') await loadScopes();
  });
});

async function loadSystems() {
  state.systems = await api('/api/admin/systems');
  renderSystems();
  renderScopeSystemOptions();
}

function renderScopeSystemOptions() {
  const select = document.getElementById('scope-system');
  if (select) {
    const previous = select.value;
    select.innerHTML = '';
    if (state.systems.length === 0) {
      const opt = document.createElement('option');
      opt.value = '';
      opt.textContent = '請先建立系統';
      select.appendChild(opt);
    } else {
      for (const sys of state.systems) {
        const opt = document.createElement('option');
        opt.value = sys.id;
        opt.textContent = `${sys.name} (${sys.code})`;
        select.appendChild(opt);
      }
      if (previous && state.systems.some((s) => s.id === previous)) {
        select.value = previous;
      }
    }
  }

  const filter = document.getElementById('scope-system-filter');
  if (filter) {
    const prevFilter = filter.value;
    filter.innerHTML = '<option value="">全部系統</option>';
    for (const sys of state.systems) {
      const opt = document.createElement('option');
      opt.value = sys.id;
      opt.textContent = `${sys.name} (${sys.code})`;
      filter.appendChild(opt);
    }
    if (prevFilter && state.systems.some((s) => s.id === prevFilter)) {
      filter.value = prevFilter;
    }
  }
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
  renderIssueScopesCheckboxes();
  await loadKeys(systemId);
}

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

document.getElementById('system-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  const code = document.getElementById('system-code').value.trim();
  const name = document.getElementById('system-name').value.trim();
  await api('/api/admin/systems', {
    method: 'POST',
    body: JSON.stringify({ code, name, description: '' })
  });
  e.target.reset();
  await loadSystems();
});

async function loadScopes() {
  state.scopes = await api('/api/admin/scopes');
  renderScopesTable();
  renderIssueScopesCheckboxes();
}

document.getElementById('scope-system-filter').addEventListener('change', renderScopesTable);

function renderScopesTable() {
  const container = document.getElementById('scopes-grouped-container');
  container.innerHTML = '';
  const selectedFilter = document.getElementById('scope-system-filter')?.value || '';
  const rows = selectedFilter
    ? state.scopes.filter((s) => s.systemId === selectedFilter)
    : state.scopes;

  if (rows.length === 0) {
    container.innerHTML = '<p class="muted">目前尚無 Scope 資料。</p>';
    return;
  }

  const groups = new Map();
  for (const s of rows) {
    if (!groups.has(s.systemId)) {
      groups.set(s.systemId, {
        systemId: s.systemId,
        systemName: s.systemName,
        systemCode: s.systemCode,
        items: []
      });
    }
    groups.get(s.systemId).items.push(s);
  }

  for (const group of groups.values()) {
    const section = document.createElement('div');
    section.className = 'subcard';
    section.dataset.testid = `scope-system-group-${group.systemCode}`;
    section.innerHTML = `
      <div class="row-between" style="margin-bottom: 8px;">
        <strong>${escapeHtml(group.systemName)} <span class="muted">(${escapeHtml(group.systemCode)})</span></strong>
        <span class="badge">${group.items.length} 個 Scope</span>
      </div>
      <table>
        <thead>
          <tr><th>名稱</th><th>說明</th><th>狀態</th><th>操作</th></tr>
        </thead>
        <tbody></tbody>
      </table>
    `;

    const tbody = section.querySelector('tbody');
    for (const s of group.items) {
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

    container.appendChild(section);
  }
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
  renderScopeSystemOptions();
  document.getElementById('scope-name').value = '';
  document.getElementById('scope-description').value = '';
  document.getElementById('create-scope-modal').classList.remove('hidden');
});

document.getElementById('create-scope-cancel-btn').addEventListener('click', () => {
  document.getElementById('create-scope-modal').classList.add('hidden');
});

document.getElementById('scope-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  const systemId = document.getElementById('scope-system').value;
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
  await Promise.all([loadScopes(), state.selectedSystemId ? loadKeys(state.selectedSystemId) : Promise.resolve()]);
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

function openKeyModal(rotateTarget = null) {
  if (!state.selectedSystemId) return;
  const isRotate = Boolean(rotateTarget);
  state.rotateKeyId = isRotate ? rotateTarget.keyId : null;

  document.getElementById('issue-key-modal-title').textContent = isRotate
    ? `重發 Key（Rotate）：${rotateTarget.keyId}`
    : '頒發新 Key';
  document.getElementById('issue-key-submit-btn').textContent = isRotate ? '確認重發' : '頒發 Key';

  const algSelect = document.getElementById('key-algorithm');
  algSelect.value = isRotate ? rotateTarget.algorithm : 'HMAC-SHA256';
  algSelect.disabled = isRotate;
  updateAlgorithmUi(algSelect.value);

  const graceBox = document.getElementById('rotate-grace-box');
  const graceInput = document.getElementById('rotate-grace-seconds');
  if (isRotate) {
    graceBox.classList.remove('hidden');
    graceInput.value = '86400';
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
      body: JSON.stringify({ gracePeriodSeconds, publicKeyPem, scopeIds })
    });
    state.rotateKeyId = null;
  } else {
    result = await api(`/api/admin/systems/${state.selectedSystemId}/keys`, {
      method: 'POST',
      body: JSON.stringify({ algorithm, scopeIds, publicKeyPem })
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
      <div class="field" style="margin-top: 8px; margin-bottom: 4px;">
        <span class="muted">Scopes：</span>
        <div class="checkbox-group" data-testid="key-scopes-inline" style="margin-top: 4px;"></div>
      </div>
      <div class="actions-bar">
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
    if (systemScopes.length === 0) {
      scopesBox.innerHTML = '<span class="muted">（此系統尚未建立可用的 Scope）</span>';
    } else {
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
          label.querySelector('input').addEventListener('change', async () => {
            const scopeIds = Array.from(scopesBox.querySelectorAll('input:checked')).map((el) => el.value);
            await api(`/api/admin/keys/${k.keyId}/scopes`, {
              method: 'PUT',
              body: JSON.stringify({ scopeIds })
            });
            await loadKeys(state.selectedSystemId);
          });
        }
        scopesBox.appendChild(label);
      }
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
        await api(`/api/admin/keys/${k.keyId}/activate`, { method: 'POST' });
        await loadKeys(state.selectedSystemId);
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



function openRevokeModal(keyId) {
  state.pendingKeyId = keyId;
  document.getElementById('revoke-reason').value = 'Revoked by admin';
  document.getElementById('revoke-modal').classList.remove('hidden');
}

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

document.getElementById('refresh-audit-btn').addEventListener('click', () => {
  state.auditCursorStack = [null];
  loadAuditLogs();
});

document.getElementById('audit-action-filter').addEventListener('change', () => {
  state.auditCursorStack = [null];
  loadAuditLogs();
});

document.getElementById('audit-page-size').addEventListener('change', (e) => {
  state.auditPageSize = parseInt(e.target.value, 10) || 20;
  state.auditCursorStack = [null];
  loadAuditLogs();
});

document.getElementById('audit-prev-btn').addEventListener('click', () => {
  if (state.auditCursorStack.length > 1) {
    state.auditCursorStack.pop();
    loadAuditLogs();
  }
});

document.getElementById('audit-next-btn').addEventListener('click', () => {
  if (state.auditHasNext && state.auditNextCursor) {
    state.auditCursorStack.push(state.auditNextCursor);
    loadAuditLogs();
  }
});

async function loadAuditLogs() {
  const action = document.getElementById('audit-action-filter').value;
  const currentCursor = state.auditCursorStack[state.auditCursorStack.length - 1];
  const params = new URLSearchParams({
    pageSize: String(state.auditPageSize)
  });
  if (currentCursor) {
    params.set('cursor', currentCursor);
  }
  if (action) {
    params.set('action', action);
  }

  const res = await api(`/api/admin/audit-logs?${params.toString()}`);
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
    `第 ${state.auditCursorStack.length} 頁（Cursor 分頁，本頁 ${res.items.length} 筆）`;
  document.getElementById('audit-prev-btn').disabled = state.auditCursorStack.length <= 1;
  document.getElementById('audit-next-btn').disabled = !state.auditHasNext;
}

function escapeHtml(str) {
  return String(str ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

init();
