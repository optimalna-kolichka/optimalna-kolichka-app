// Обща функция за заявките (т. 4.1.6): добавя CSRF токена и превръща грешките в текст на български.
import { messages } from './messages.bg.js';

export async function api(path, options = {}) {
  const headers = { 'Content-Type': 'application/json', ...(options.headers ?? {}) };
  const csrf = document.cookie.match(/(?:^|; )XSRF-TOKEN=([^;]+)/);
  if (csrf) headers['X-CSRF-TOKEN'] = decodeURIComponent(csrf[1]);

  let response;
  try {
    response = await fetch(path, { ...options, headers, credentials: 'same-origin' });
  } catch {
    throw new Error(messages.networkError);
  }
  if (response.status === 204) return null;
  const body = await response.json().catch(() => null);
  if (!response.ok) {
    const error = new Error(messages.errors[body?.errorCode] ?? body?.title ?? response.statusText);
    error.status = response.status;
    error.body = body;
    throw error;
  }
  return body;
}
