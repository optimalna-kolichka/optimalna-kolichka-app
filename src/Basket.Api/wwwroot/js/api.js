// Общ REST клиент: запазва статус и ProblemDetails за обработка на 409/422.
import { messages } from './messages.bg.js';
import { mockFetch } from './mock-api.js';

export const mockMode = new URLSearchParams(location.search).get('mock') === '1';

export class ApiError extends Error {
  constructor(status, body, message) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.body = body;
    this.errorCode = body?.errorCode ?? null;
  }
}

function csrfToken() {
  const cookie = document.cookie.split(';').map(part => part.trim())
    .find(part => part.startsWith('XSRF-TOKEN='));
  if (!cookie) return null;
  try { return decodeURIComponent(cookie.slice('XSRF-TOKEN='.length)); }
  catch { return null; }
}

function errorMessage(status, code) {
  if (code === 'MOCK_UNAVAILABLE') return messages.mockUnavailable;
  return (Object.prototype.hasOwnProperty.call(messages.errors, code) ? messages.errors[code] : null)
    ?? messages.http[status] ?? messages.unknownError;
}

export async function api(path, options = {}) {
  const url = new URL(path, location.origin);
  if (url.origin !== location.origin || !url.pathname.startsWith('/api/')) {
    throw new ApiError(400, null, messages.http[400]);
  }
  const method = (options.method ?? 'GET').toUpperCase();
  const headers = new Headers(options.headers);
  headers.set('Accept', 'application/json');

  let body = options.body;
  if (body != null) {
    headers.set('Content-Type', 'application/json');
    if (typeof body !== 'string') body = JSON.stringify(body);
  }

  let response;
  try {
    if (mockMode) {
      response = await mockFetch(method, url, options.signal, body);
    } else {
      if (!['GET', 'HEAD', 'OPTIONS'].includes(method)) {
        // GET минава през antiforgery middleware след удостоверяването.
        // Нов токен е нужен и след вход/изход, когато потребителят се сменя.
        const tokenResponse = await fetch('/api/auth/me', {
          credentials: 'same-origin', cache: 'no-store', signal: options.signal,
        });
        if (!tokenResponse.ok) throw new ApiError(tokenResponse.status, null, errorMessage(tokenResponse.status));
        const token = csrfToken();
        if (!token) throw new ApiError(400, null, messages.csrfMissing);
        headers.set('X-CSRF-TOKEN', token);
      }
      response = await fetch(url, { ...options, method, headers, body,
        credentials: 'same-origin', cache: 'no-store' });
    }
  } catch (error) {
    if (error instanceof ApiError || error.name === 'AbortError') throw error;
    throw new ApiError(0, null, messages.networkError);
  }

  if (response.status === 204) return null;
  const data = await response.json().catch(() => null);
  if (!response.ok) {
    if (response.status === 401 && !url.pathname.startsWith('/api/auth/') && typeof window !== 'undefined') {
      window.dispatchEvent(new Event('basket:auth-required'));
    }
    throw new ApiError(response.status, data, errorMessage(response.status, data?.errorCode));
  }
  if (data === null) throw new ApiError(response.status, null, messages.invalidResponse);
  return data;
}
