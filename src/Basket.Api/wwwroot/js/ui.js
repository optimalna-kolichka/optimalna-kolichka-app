import { messages as m } from './messages.bg.js';
import { ApiError } from './api.js';

// Данни от API се поставят като текст, не като innerHTML.
export function el(tag, text, className) {
  const node = document.createElement(tag);
  if (text != null) node.textContent = text;
  if (className) node.className = className;
  return node;
}
export function panel(title) {
  const node = el('section', null, 'panel');
  if (title) node.append(el('h3', title));
  return node;
}
export function facts(entries) {
  const dl = el('dl');
  for (const [label, value] of entries) {
    const row = el('div');
    row.append(el('dt', label), el('dd', value ?? '—'));
    dl.append(row);
  }
  return dl;
}
export function list(items, render) {
  if (!items?.length) return el('p', m.empty, 'muted');
  const ul = el('ul');
  for (const item of items) {
    const li = el('li');
    render(li, item);
    ul.append(li);
  }
  return ul;
}
export function errorView(root, error) {
  if (error.name === 'AbortError') return;
  const p = el('p', error instanceof ApiError ? error.message : m.unknownError, 'error');
  p.setAttribute('role', 'alert');
  root.replaceChildren(p);
}
export const money = value => value == null ? '—' :
  new Intl.NumberFormat('bg-BG', { style: 'currency', currency: 'EUR' }).format(value);
export const number = value => new Intl.NumberFormat('bg-BG').format(value);
export function date(value) {
  if (!value) return '—';
  return new Intl.DateTimeFormat('bg-BG', { dateStyle: 'medium', timeZone: 'UTC' }).format(new Date(value));
}
