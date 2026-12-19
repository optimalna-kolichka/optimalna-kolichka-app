// Локален демо store. Данните са само в паметта и не се изпращат към сървъра.
import { catalogChoices, validateDraft, itemKey, permissions } from './list-editor.js';
const json = (body, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
const error = (status, errorCode) => json({ errorCode }, status);
const noContent = () => new Response(null, { status: 204 });
const now = () => new Date().toISOString();
const members = (userId, userName, isOwner = false) => ({ userId, userName, isOwner, addedAt: now() });
let statePromise;
async function load(file) {
  const response = await fetch(new URL(`../mock/${file}`, import.meta.url), { cache: 'no-store' });
  if (!response.ok) throw new Error('mock fixture unavailable');
  return response.json();
}
function initialize() {
  if (!statePromise) statePromise = Promise.all([load('list.json'), load('lists.json'), load('products.json')]).then(([seed, summaries, products]) => {
    const labels = new Map(products.flatMap(catalogChoices).map(i => [itemKey(i), i]));
    const list = { ...seed, updatedAt: summaries.find(s => s.id === seed.id)?.updatedAt ?? now() };
    list.members = list.members.map(m => ({ ...m, userId: `mock-${m.userName.toLowerCase()}` }));
    list.items = list.items.map(i => ({ ...labels.get(itemKey(i)), ...i }));
    return { lists: new Map([[list.id, list]]), nextId: list.id + 1, labels };
  }).catch(e => { statePromise = undefined; throw e; });
  return statePromise;
}
const touch = list => { list.version += 1; list.updatedAt = now(); };
function dto(list) { const { updatedAt, ...value } = list; return value; }
function conflict(list) { return json({ status: 409, errorCode: 'LIST_CONFLICT', current: dto(list) }, 409); }
function summary(list, id) { return { id: list.id, name: list.name,
  isOwner: permissions(list, id).manage, items: list.items.length, updatedAt: list.updatedAt }; }

export async function mockLists(method, url, body, session, users, signal) {
  if (!session.isAuthenticated) return error(401, 'AUTH_REQUIRED');
  let input;
  try { input = typeof body === 'string' ? JSON.parse(body) : body; }
  catch { return error(400, 'INVALID_ITEMS'); }
  let state;
  try { state = await initialize(); } catch { return error(501, 'MOCK_UNAVAILABLE'); }
  if (signal?.aborted) throw new DOMException('Aborted', 'AbortError');
  const { lists, labels } = state;
  const userId = session.userId;
  if (url.pathname === '/api/lists') {
    if (method === 'GET') return json([...lists.values()].filter(l => permissions(l, userId).edit)
      .sort((a, b) => b.updatedAt.localeCompare(a.updatedAt) || b.id - a.id).map(l => summary(l, userId)));
    if (method === 'POST') {
      const name = typeof input?.name === 'string' ? input.name.trim() : '';
      if (!name) return error(400, 'INVALID_LIST_NAME');
      const list = { id: state.nextId++, name, items: [], members: [members(userId, session.userName, true)], version: 1, updatedAt: now() };
      lists.set(list.id, list);
      return json(dto(list));
    }
  }
  const match = /^\/api\/lists\/(\d+)(?:\/members(?:\/([^/]+))?)?$/.exec(url.pathname);
  if (!match) return error(501, 'MOCK_UNAVAILABLE');
  const list = lists.get(Number(match[1]));
  const access = list && permissions(list, userId);
  if (!list || !access.edit) return error(404, 'LIST_NOT_FOUND');
  if (!url.pathname.includes('/members')) {
    if (method === 'GET') return json(dto(list));
    if (method === 'DELETE') {
      if (!access.manage) return error(403, 'LIST_FORBIDDEN');
      lists.delete(list.id); return noContent();
    }
    if (method === 'PUT') {
      if (url.searchParams.get('scenario') === 'conflict') {
        list.name = 'Обновен от друг член списък'; touch(list); return conflict(list);
      }
      if (!Number.isInteger(input?.version)) return error(400, 'INVALID_VERSION');
      if (input.version !== list.version) return conflict(list);
      if (!Array.isArray(input.items) || input.items.some(i => !i || typeof i.anyEquivalent !== 'boolean')) return error(400, 'INVALID_ITEMS');
      const hydrated = [];
      for (const item of input.items) {
        const label = labels.get(itemKey(item));
        if (!label) return error(400, 'PRODUCT_NOT_FOUND');
        hydrated.push({ ...label, canonicalId: item.canonicalId, chainProductId: item.chainProductId, qty: item.qty });
      }
      const { payload, errorCode } = validateDraft({ name: input.name, version: input.version, items: hydrated });
      if (errorCode) return error(400, errorCode);
      list.name = payload.name; list.items = hydrated.map(i => ({ ...i, qty: Number(i.qty) })); touch(list);
      return json(dto(list));
    }
  } else {
    if (method === 'POST' && !match[2]) {
      if (!access.manage) return error(403, 'LIST_FORBIDDEN');
      const key = String(input?.userName ?? '').trim().toLowerCase();
      if (!key) return error(400, 'INVALID_MEMBER_NAME');
      const user = users.get(key);
      if (!user) return error(404, 'LIST_NOT_FOUND');
      if (!list.members.some(m => m.userId === user.userId)) { list.members.push(members(user.userId, user.userName)); touch(list); }
      return json({ members: list.members });
    }
    if (method === 'DELETE' && match[2]) {
      let id;
      try { id = decodeURIComponent(match[2]); } catch { return error(400, 'INVALID_MEMBER_NAME'); }
      if (!access.manage && userId !== id) return error(403, 'LIST_FORBIDDEN');
      const member = list.members.find(m => m.userId === id);
      if (!member) return error(404, 'LIST_NOT_FOUND');
      if (member.isOwner) return error(403, 'LIST_FORBIDDEN');
      list.members = list.members.filter(m => m.userId !== id); touch(list);
      return json({ members: id === userId ? [] : list.members });
    }
  }
  return error(501, 'MOCK_UNAVAILABLE');
}
