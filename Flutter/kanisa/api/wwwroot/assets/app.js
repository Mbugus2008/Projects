// Shared helpers for the Kanisa API pages.
const DEFAULT_TENANT = 'kirigiti';
const TENANT_KEY = 'kanisa.tenant';

function getTenant() {
  return localStorage.getItem(TENANT_KEY) || DEFAULT_TENANT;
}

function setTenant(value) {
  const tenant = (value || DEFAULT_TENANT).trim() || DEFAULT_TENANT;
  localStorage.setItem(TENANT_KEY, tenant);
  return tenant;
}

async function api(path, options = {}) {
  const response = await fetch(path, {
    ...options,
    headers: {
      'X-Client-Identifier': getTenant(),
      ...(options.body ? { 'Content-Type': 'application/json' } : {}),
      ...(options.headers || {})
    }
  });

  const text = await response.text();
  let body;
  try {
    body = text ? JSON.parse(text) : null;
  } catch {
    body = text;
  }

  return { status: response.status, ok: response.ok, body };
}

function render(targetId, status, body) {
  const target = document.getElementById(targetId);
  if (!target) return;

  const badge = status >= 200 && status < 300
    ? `<span class="badge ok">HTTP ${status}</span>`
    : `<span class="badge err">HTTP ${status}</span>`;

  target.innerHTML = badge;
  const pre = document.createElement('pre');
  pre.style.marginTop = '10px';
  pre.textContent = typeof body === 'string' ? body : JSON.stringify(body, null, 2);
  target.appendChild(pre);
}

function setError(targetId, message) {
  const target = document.getElementById(targetId);
  if (target) {
    target.innerHTML = `<span class="badge err">failed</span>`;
    const pre = document.createElement('pre');
    pre.style.marginTop = '10px';
    pre.textContent = message;
    target.appendChild(pre);
  }
}

// Bind the tenant selector/input present on every page.
document.addEventListener('DOMContentLoaded', () => {
  for (const input of document.querySelectorAll('[data-tenant-input]')) {
    input.value = getTenant();
    input.addEventListener('change', () => setTenant(input.value));
  }
});
