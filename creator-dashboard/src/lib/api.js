// Same-origin calls to the API (the create host passes /creator-hub and /_h through). Writes carry the session's
// CSRF token, learned from the first 403 the way the Roblox web client does it.
import { withWorkspace } from './workspace.svelte.js';

let csrf = '';

export class ApiError extends Error {
  constructor(status, message) { super(message); this.status = status; }
}

export async function api(path, { method = 'GET', body, form } = {}) {
  for (let attempt = 0; attempt < 2; attempt++) {
    const headers = { 'x-csrf-token': csrf };
    if (body !== undefined) headers['content-type'] = 'application/json';
    const res = await fetch(withWorkspace(path), { method, headers, credentials: 'include', body: form ?? (body === undefined ? undefined : JSON.stringify(body)) });
    if (res.status === 403 && res.headers.get('x-csrf-token') && attempt === 0) { csrf = res.headers.get('x-csrf-token'); continue; }
    const text = await res.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch { /* not JSON */ }
    if (!res.ok) {
      const message = data?.errors?.[0]?.message ?? data?.message ?? (res.status === 401 ? 'Log in to continue.' : `Request failed (${res.status}).`);
      throw new ApiError(res.status, message);
    }
    return data;
  }
}

export const exp = (id, rest = '') => `/creator-hub/api/experiences/${id}${rest}`;

// Thumbnails come from the batch thumbnails API; missing ones fall back to the default icon.
export async function gameIcons(ids) {
  if (!ids.length) return {};
  try {
    const r = await api(`/_h/thumbnails/v1/games/icons?universeIds=${ids.join(',')}&size=256x256&format=Png&isCircular=false`);
    return Object.fromEntries((r?.data ?? []).filter(x => x.imageUrl).map(x => [x.targetId, x.imageUrl]));
  } catch { return {}; }
}

export async function assetThumbs(ids) {
  if (!ids.length) return {};
  try {
    const r = await api(`/_h/thumbnails/v1/assets?assetIds=${ids.join(',')}&size=150x150&format=Png&isCircular=false`);
    return Object.fromEntries((r?.data ?? []).filter(x => x.imageUrl).map(x => [x.targetId, x.imageUrl]));
  } catch { return {}; }
}

export const fmt = {
  number: n => new Intl.NumberFormat('en-US').format(n ?? 0),
  compact: n => new Intl.NumberFormat('en-US', { notation: 'compact', maximumFractionDigits: 1 }).format(n ?? 0),
  date: d => d ? new Date(d).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' }) : '',
  dateTime: d => d ? new Date(d).toLocaleString('en-US', { month: 'short', day: 'numeric', year: 'numeric', hour: 'numeric', minute: '2-digit' }) : '',
  bytes: b => b >= 1048576 ? `${(b / 1048576).toFixed(1)} MB` : `${Math.max(1, Math.round((b ?? 0) / 1024))} KB`,
  duration: s => s >= 3600 ? `${Math.floor(s / 3600)}h ${Math.floor(s % 3600 / 60)}m` : s >= 60 ? `${Math.floor(s / 60)}m ${s % 60}s` : `${s ?? 0}s`,
};

// A multipart upload that reports progress (fetch can't). Same CSRF retry as api().
export function upload(path, form, onProgress) {
  const send = attempt => new Promise((resolve, reject) => {
    const x = new XMLHttpRequest();
    x.open('POST', withWorkspace(path));
    x.withCredentials = true;
    x.setRequestHeader('x-csrf-token', csrf);
    x.upload.onprogress = e => { if (e.lengthComputable) onProgress?.(e.loaded / e.total); };
    x.onload = () => {
      const token = x.getResponseHeader('x-csrf-token');
      if (x.status === 403 && token && attempt === 0) { csrf = token; resolve(send(1)); return; }
      let data = null;
      try { data = x.responseText ? JSON.parse(x.responseText) : null; } catch { /* not JSON */ }
      if (x.status >= 200 && x.status < 300) { resolve(data); return; }
      const message = x.status === 413 ? 'That file is too large to upload here.' : data?.errors?.[0]?.message ?? data?.message ?? `Upload failed (${x.status}).`;
      reject(new ApiError(x.status, message));
    };
    x.onerror = () => reject(new ApiError(0, 'The upload was interrupted. Check your connection and try again.'));
    x.send(form);
  });
  return send(0);
}
