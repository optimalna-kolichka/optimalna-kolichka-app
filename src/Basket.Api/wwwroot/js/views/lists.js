import { api, mockMode } from '../api.js';
import { messages as m } from '../messages.bg.js';
import { el, panel, facts, list, date, money } from '../ui.js';
import { MAX_ITEMS, MAX_QTY, draftFromList, permissions, catalogChoices, shoppingCatalog, itemConflict, itemLabel,
  quantityUnit, wholeQuantity, validateDraft, conflictCurrent, itemKey } from '../list-editor.js';

const t = m.lists;
const messageFor = code => m.errors[code] ?? m.unknownError;
const labelFor = item => `${itemLabel(item)}${item.chainName ? ` — ${item.chainName}` : ''}`;
const unitFor = item => t.units[quantityUnit(item)] ?? quantityUnit(item);
const endpoint = id => `/api/lists/${id}`;

export async function render(root, { signal, session } = {}) {
  const userId = session?.userId;
  if (!userId) { root.replaceChildren(el('p', m.auth.required)); return; }
  let summaries = [];
  let current = null, draft = null, conflict = null, previousDraft = null;
  let dirty = false, busy = false, query = '', results = [];
  const notices = el('div', null, 'stack');
  const sidebar = el('div', null, 'stack');
  const detail = el('div', null, 'stack');
  const columns = el('div', null, 'columns lists-columns');
  columns.append(sidebar, detail);
  root.replaceChildren(notices, columns);

  function feedback(message, error = false) {
    const p = el('p', message, error ? 'error' : 'notice');
    p.setAttribute('role', error ? 'alert' : 'status');
    notices.replaceChildren(p);
  }
  function control(node, { clean = false, requiresDirty = false, blocked = false } = {}) {
    node.dataset.control = '1';
    if (clean) node.dataset.clean = '1';
    if (requiresDirty) node.dataset.requiresDirty = '1';
    if (blocked) node.dataset.blocked = '1';
    return node;
  }
  function action(label, fn, options = {}) {
    const node = control(el('button', label, options.danger ? 'danger-button' : 'secondary'), options);
    node.type = 'button';
    node.addEventListener('click', fn);
    return node;
  }
  function field(text, id, type = 'text', value = '') {
    const wrap = el('div');
    const input = control(el('input'));
    input.type = type; input.id = id; input.value = value; input.required = true;
    const label = el('label', text); label.htmlFor = id;
    wrap.append(label, input);
    return { wrap, input };
  }
  function submit(text, options = {}) {
    const button = control(el('button', text), options);
    button.type = 'submit';
    return button;
  }
  function sync() {
    root.setAttribute('aria-busy', String(busy));
    for (const node of root.querySelectorAll('[data-control]')) node.disabled = busy ||
      (node.dataset.clean === '1' && (dirty || !!conflict)) ||
      (node.dataset.requiresDirty === '1' && !dirty) || node.dataset.blocked === '1';
    const reminder = detail.querySelector('[data-dirty-notice]');
    if (reminder) reminder.hidden = !dirty;
  }
  function markDirty() { dirty = true; sync(); }
  function adopt(data) {
    current = data; draft = draftFromList(data); dirty = false; conflict = null;
    renderDetail(); renderSidebar();
  }
  function reset() {
    current = draft = conflict = previousDraft = null;
    dirty = false; results = []; query = '';
    renderDetail(); renderSidebar();
  }
  async function refreshSummaries() {
    try { summaries = await api('/api/lists', { signal }); renderSidebar(); }
    catch (error) { if (error.name !== 'AbortError') feedback(error.message || m.unknownError, true); }
  }
  async function run(operation, { listAction = false } = {}) {
    if (busy || signal?.aborted) return;
    busy = true; notices.replaceChildren(); sync();
    try { await operation(); }
    catch (error) {
      if (error.name === 'AbortError' || signal?.aborted) return;
      const server = listAction && current ? conflictCurrent(error, current.id) : null;
      if (server) { conflict = server; renderDetail(); feedback(t.conflict, true); }
      else if (listAction && current && error.status === 404) {
        // 404 може да е неизвестен поканен потребител или загубен достъп.
        try {
          const latest = await api(endpoint(current.id), { signal });
          if (!dirty) adopt(latest);
          feedback(error.message || m.unknownError, true);
        } catch (checkError) {
          if (checkError.name === 'AbortError') return;
          if (checkError.status === 404) { reset(); await refreshSummaries(); feedback(t.unavailableList, true); }
          else feedback(checkError.message || m.unknownError, true);
        }
      } else {
        feedback(error.message || m.unknownError, true);
      }
    } finally { busy = false; sync(); }
  }
  function renderSidebar() {
    const create = panel(t.create);
    const form = el('form', null, 'stack');
    const name = field(t.name, 'new-list-name');
    name.input.dataset.clean = '1';
    form.append(name.wrap, submit(t.create, { clean: true }));
    form.addEventListener('submit', event => {
      event.preventDefault();
      if (dirty || conflict) return;
      const value = name.input.value.trim();
      if (!value) return feedback(messageFor('INVALID_LIST_NAME'), true);
      void run(async () => {
        const data = await api('/api/lists', { method: 'POST', body: { name: value }, signal });
        query = ''; results = []; previousDraft = null; adopt(data); feedback(t.created);
        await refreshSummaries();
      });
    });
    create.append(form);
    const cards = panel(t.myLists);
    cards.classList.add('stack');
    cards.append(action(m.refresh, () => void run(refreshSummaries), { clean: true }));
    if (!summaries.length) cards.append(el('p', t.emptyLists, 'muted'));
    for (const summary of summaries) {
      const card = el('section', null, 'list-summary stack');
      card.append(el('h3', summary.name), facts([[m.positions, summary.items],
        [m.status, summary.isOwner ? m.owner : m.member], [m.updatedAt, date(summary.updatedAt)]]));
      const open = action(m.openList, () => void run(async () => {
        const data = await api(endpoint(summary.id), { signal });
        query = ''; results = []; previousDraft = null; adopt(data);
      }), { clean: true });
      if (current?.id === summary.id) open.setAttribute('aria-current', 'true');
      card.append(open); cards.append(card);
    }
    sidebar.replaceChildren(create, cards); sync();
  }
  function readOnlyList(title, value) {
    const box = panel(title);
    box.append(facts([[t.name, value.name], [m.version, value.version]]));
    box.append(list(value.items, (li, item) => { li.textContent = `${labelFor(item)} × ${item.qty} ${unitFor(item)}`; }));
    return box;
  }
  function renderConflict() {
    const box = panel(t.conflict);
    box.classList.add('stack');
    box.append(readOnlyList(t.currentServer, conflict), readOnlyList(t.attempted, draft),
      el('p', t.retryManually));
    box.append(action(t.loadCurrent, () => {
      previousDraft = draftFromList(draft); adopt(conflict); feedback(t.retryManually);
    }));
    detail.append(box);
  }
  function save(simulate = false) {
    if (!dirty || conflict || !current) return;
    const { errorCode, payload } = validateDraft(draft);
    if (errorCode) { feedback(messageFor(errorCode), true); return; }
    void run(async () => {
      const data = await api(endpoint(current.id) + (simulate && mockMode ? '?scenario=conflict' : ''), {
        method: 'PUT', body: payload, signal,
      });
      previousDraft = null; adopt(data); feedback(t.saved); await refreshSummaries();
    }, { listAction: true });
  }
  function renderEditor() {
    const box = panel();
    box.classList.add('stack');
    box.append(el('h3', current.name), facts([[m.version, current.version], [m.positions, t.itemCount(draft.items.length)]]));
    const form = el('form', null, 'stack');
    const name = field(t.name, 'list-name', 'text', draft.name);
    name.input.addEventListener('input', () => { draft.name = name.input.value; markDirty(); });
    form.append(name.wrap);
    if (!draft.items.length) form.append(el('p', t.noItems, 'muted'));
    for (const [index, item] of draft.items.entries()) {
      const row = el('section', null, 'list-item stack');
      row.append(el('strong', labelFor(item)), el('p', item.anyEquivalent ? m.equivalent : m.concrete, 'muted'));
      const qty = field(`${t.quantity} (${unitFor(item) || m.positions})`, `list-qty-${index}`, 'number', item.qty);
      qty.input.min = wholeQuantity(item) ? '1' : '0.001';
      qty.input.max = String(wholeQuantity(item) ? Math.floor(MAX_QTY) : MAX_QTY);
      qty.input.step = wholeQuantity(item) ? '1' : '0.001';
      qty.input.addEventListener('input', () => { item.qty = qty.input.value; markDirty(); });
      row.append(qty.wrap, action(t.remove, () => { draft.items.splice(index, 1); markDirty(); renderDetail(); }));
      form.append(row);
    }
    const reminder = el('p', t.dirty, 'notice'); reminder.dataset.dirtyNotice = '1';
    form.append(reminder, el('p', t.dirtyNavigation, 'muted'));
    const actions = el('div', null, 'row');
    actions.append(submit(t.save, { requiresDirty: true }), action(t.cancel, () => {
      draft = draftFromList(current); dirty = false; renderDetail(); renderSidebar();
    }, { requiresDirty: true }));
    if (mockMode) actions.append(action(t.simulateConflict, () => save(true), { requiresDirty: true }));
    form.append(actions);
    form.addEventListener('submit', event => { event.preventDefault(); save(); });
    box.append(form);
    detail.append(box);
  }
  function renderSearch() {
    const box = panel(t.searchProducts);
    box.classList.add('stack');
    const form = el('form', null, 'stack');
    const term = field(m.searchLabel, 'list-product-query', 'text', query);
    term.input.placeholder = m.searchPlaceholder;
    term.input.addEventListener('input', () => { query = term.input.value; });
    form.append(term.wrap, submit(m.search));
    form.addEventListener('submit', event => {
      event.preventDefault();
      if (!query.trim()) return feedback(messageFor('EMPTY_SEARCH'), true);
      void run(async () => {
        results = shoppingCatalog(await api(`/api/products?q=${encodeURIComponent(query.trim())}`, { signal }), mockMode);
        renderDetail(); if (!results.length) feedback(m.empty);
      });
    });
    box.append(form);
    for (const product of results) {
      const card = el('section', null, 'list-item stack');
      card.append(el('h3', product.name));
      for (const choice of catalogChoices(product)) {
        const reason = itemConflict(draft.items, choice);
        const label = choice.anyEquivalent ? `${t.addEquivalent} (${unitFor(choice)})` :
          `${t.addConcrete} — ${choice.chainName ?? ''} №${choice.chainProductId}${Number.isFinite(choice.offerPrice) ? ` · ${money(choice.offerPrice)}` : ''}`;
        const exists = draft.items.some(i => itemKey(i) === itemKey(choice));
        const button = action(exists ? t.chosen : label, () => {
          const error = itemConflict(draft.items, choice);
          if (error) return feedback(messageFor(error), true);
          draft.items.push({ ...choice }); markDirty(); renderDetail();
        }, { blocked: !!reason });
        if (reason && !exists) { button.title = messageFor(reason); card.append(button, el('p', messageFor(reason), 'muted')); }
        else card.append(button);
      }
      box.append(card);
    }
    detail.append(box);
  }
  function renderMembers(access) {
    const box = panel(m.members); box.classList.add('stack');
    box.append(list(current.members, (li, member) => {
      li.append(el('span', `${member.userName} — ${member.isOwner ? m.owner : m.member}`));
      if (access.manage && !member.isOwner) li.append(action(t.remove, () => {
        if (!window.confirm(t.confirmRemove(member.userName))) return;
        void run(async () => {
          await api(`${endpoint(current.id)}/members/${encodeURIComponent(member.userId)}`, { method: 'DELETE', signal });
          adopt(await api(endpoint(current.id), { signal })); feedback(t.updatedMembers); await refreshSummaries();
        }, { listAction: true });
      }, { clean: true }));
    }));
    if (access.manage) {
      const form = el('form', null, 'stack');
      const name = field(t.userName, 'list-member-name'); name.input.dataset.clean = '1';
      form.append(name.wrap, submit(t.invite, { clean: true }));
      form.addEventListener('submit', event => {
        event.preventDefault();
        if (dirty || !name.input.value.trim()) return;
        const userName = name.input.value.trim();
        void run(async () => {
          await api(`${endpoint(current.id)}/members`, { method: 'POST', body: { userName }, signal });
          adopt(await api(endpoint(current.id), { signal })); feedback(t.invited); await refreshSummaries();
        }, { listAction: true });
      });
      box.append(form, action(t.delete, () => {
        if (!window.confirm(t.confirmDelete(current.name))) return;
        void run(async () => {
          await api(endpoint(current.id), { method: 'DELETE', signal });
          reset(); feedback(t.deleted); await refreshSummaries();
        }, { listAction: true });
      }, { clean: true, danger: true }));
    } else if (access.leave) {
      box.append(el('p', t.memberOnly, 'muted'), action(t.leave, () => {
        if (!window.confirm(t.confirmLeave(current.name))) return;
        void run(async () => {
          await api(`${endpoint(current.id)}/members/${encodeURIComponent(userId)}`, { method: 'DELETE', signal });
          reset(); feedback(t.left); await refreshSummaries();
        }, { listAction: true });
      }, { clean: true, danger: true }));
    }
    detail.append(box);
  }
  function renderDetail() {
    detail.replaceChildren();
    if (!current) detail.append(el('p', t.selectList, 'notice'));
    else if (conflict) renderConflict();
    else {
      const access = permissions(current, userId);
      if (!access.edit) detail.append(el('p', t.unavailableList, 'error'));
      else { renderEditor(); renderSearch(); renderMembers(access); }
      if (previousDraft) detail.append(readOnlyList(t.attempted, previousDraft));
    }
    sync();
  }
  renderSidebar(); renderDetail();
  await run(refreshSummaries);
}
