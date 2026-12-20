import { api, ApiError } from '../api.js';
import { messages as m } from '../messages.bg.js';
import { el, panel, facts, list, money, number, date } from '../ui.js';
import { importQuery, reviewQuery, storeQuery, fuelBody, reviewDecision, canRetry, retryRequest, normalizedGeo } from '../admin-data.js';

const t = m.admin;
const checked = result => {
  if (result.error) throw new ApiError(400, { errorCode: result.error }, m.errors[result.error] ?? m.http[400]);
  return result;
};
const fmt = value => value == null ? '—' : number(value);
const time = value => value ? new Intl.DateTimeFormat('bg-BG', {
  dateStyle: 'medium', timeStyle: 'short', timeZone: 'Europe/Sofia',
}).format(new Date(value)) : '—';

function field(id, label, type, attrs = {}) {
  const box = el('div'), caption = el('label', label), input = el('input');
  input.id = id; input.type = type; caption.htmlFor = id; Object.assign(input, attrs);
  box.append(caption, input);
  return { box, input };
}
function selectField(id, label, options, value) {
  const box = el('div'), caption = el('label', label), input = el('select');
  input.id = id; caption.htmlFor = id;
  for (const [v, text] of options) {
    const option = el('option', text); option.value = v; input.append(option);
  }
  input.value = value; box.append(caption, input); return { box, input };
}
function button(text, fn, css = 'secondary') {
  const b = el('button', text, css); b.type = 'button'; b.addEventListener('click', fn); return b;
}
function form(fn, ...children) {
  const f = el('form', null, 'stack');
  f.addEventListener('submit', event => { event.preventDefault(); fn(); });
  f.append(...children); return f;
}
function submit(text) {
  const b = el('button', text); b.type = 'submit'; return b;
}
function alertText(root, text, isError = false) {
  root.className = 'admin-status ' + (isError ? 'error' : 'muted');
  root.setAttribute('role', isError ? 'alert' : 'status');
  root.textContent = text;
}
function adminMessage(error) {
  // 409: локализирана причина от ProductMatcher, използвана само като текст.
  if (error?.errorCode === 'MERGE_CONFLICT' && typeof error.body?.title === 'string') {
    return error.message + ' ' + error.body.title + ' ' + t.reviewConflict;
  }
  return error instanceof ApiError ? error.message : m.unknownError;
}

function record(title) {
  const card = el('article', null, 'admin-record');
  if (title) card.append(el('h3', title)); return card;
}
function outputRows(output, rows, empty, draw) {
  output.replaceChildren(...(rows.length ? rows.map(draw) : [el('p', empty, 'muted')]));
}

export async function render(root, { signal, session } = {}) {
  if (!session?.isAuthenticated || !session.isAdmin) {
    root.replaceChildren(el('p', m.auth.adminOnly, 'notice')); return;
  }
  let locked = false;
  const columns = el('div', null, 'columns admin-columns');
  root.replaceChildren(columns);
  const request = (path, options = {}) => api(path, { ...options, signal });

  // При генерирана парола сървърът отказва административните endpoints.
  // Не заобикаляме отказа; показваме формата за смяна на парола.
  function showPasswordChange() {
    if (locked || signal?.aborted) return;
    locked = true;
    const section = panel(t.changePassword);
    const current = field('admin-current-password', t.currentPassword, 'password', { required: true, autocomplete: 'current-password' });
    const next = field('admin-new-password', t.newPassword, 'password', { required: true, autocomplete: 'new-password', minLength: 6 });
    const repeat = field('admin-repeat-password', t.repeatPassword, 'password', { required: true, autocomplete: 'new-password', minLength: 6 });
    const status = el('p', '', 'admin-status');
    const save = submit(t.changePasswordSubmit);
    let busy = false;
    const change = form(async () => {
      if (busy || signal?.aborted) return;
      if (next.input.value !== repeat.input.value) { alertText(status, t.passwordMismatch, true); return; }
      const body = { currentPassword: current.input.value, newPassword: next.input.value };
      current.input.value = next.input.value = repeat.input.value = '';
      busy = true; save.disabled = true; alertText(status, m.loading);
      try {
        await request('/api/auth/change-password', { method: 'POST', body });
        if (signal?.aborted) return;
        alertText(status, t.passwordChanged);
        await render(root, { signal, session });
      } catch (error) {
        if (!signal?.aborted) alertText(status, adminMessage(error), true);
      } finally { body.currentPassword = body.newPassword = ''; busy = false; save.disabled = false; }
    }, current.box, next.box, repeat.box, el('p', m.auth.passwordHelp, 'muted'), save);
    section.append(el('p', t.passwordRequired, 'notice'), change, status); root.replaceChildren(section);
  }

  function section(title) {
    const section = panel(title), fields = el('fieldset', null, 'stack admin-fields'), rows = el('div', null, 'stack');
    const status = el('p', '', 'admin-status');
    status.setAttribute('role','status');
    section.append(fields, status); columns.append(section);
    let busy = false;
    async function run(fn) {
      if (busy || locked || signal?.aborted) return;
      busy = true; fields.disabled = true; section.setAttribute('aria-busy','true');
      alertText(status, m.loading);
      try {
        const message = await fn();
        if (!locked && !signal?.aborted) alertText(status, message ?? '');
      } catch (error) {
        if (!signal?.aborted && error?.errorCode === 'PASSWORD_CHANGE_REQUIRED') showPasswordChange();
        else if (!locked && !signal?.aborted) alertText(status, adminMessage(error), true);
      } finally { busy = false; fields.disabled = false; section.setAttribute('aria-busy','false'); }
    }
    // Записът е еднократен; при неуспешно опресняване показваме отделно съобщение.
    async function write(path, options, refresh, resultText) {
      let result;
      try { result = await request(path, options); }
      catch (error) {
        if (error?.status === 0) throw new ApiError(0, null, error.message + ' ' + t.saveNotConfirmed);
        throw error;
      }
      if (signal?.aborted || locked) return '';
      const message = resultText(result);
      try { await refresh(); }
      catch (error) {
        if (error?.errorCode === 'PASSWORD_CHANGE_REQUIRED' || error?.name === 'AbortError') throw error;
        throw new ApiError(error.status ?? 0, null, message + ' ' + adminMessage(error) + ' ' + t.saveNotConfirmed);
      }
      return message;
    }
    return { fields, rows, run, write };
  }

  // Дневен отчет: филтър, всички статистики и ръчен retry според текущия контракт.
  const imports = section(m.imports);
  const from = field('admin-from', t.from, 'date'), to = field('admin-to', t.to, 'date');
  const range = el('div', null, 'admin-date-pair'); range.append(from.box,to.box);
  const retryDay = field('admin-retry-day', t.retryDay, 'date', { required: true });
  const loadImports = async () => {
    const rows = await request(checked(importQuery(from.input.value,to.input.value)).path);
    if (signal?.aborted || locked) return;
    outputRows(imports.rows, rows, t.importsEmpty, row => {
      const card = record(date(row.day));
      card.append(facts([
        [m.status, m.importStatuses[row.status] ?? '—'], [m.attempts, fmt(row.attempts)],
        [t.chains,fmt(row.chains)], [t.stores,fmt(row.stores)], [m.rows,fmt(row.rows)],
        [t.storesNoGeo,fmt(row.storesNoGeo)], [t.nextAttempt,time(row.nextAttemptAt)],
      ]));
      if (row.error) card.append(el('p', t.importError + ': ' + row.error, 'error'));
      const rejected = Object.entries(row.rejected ?? {});
      if (rejected.length) {
        card.append(el('strong', t.rejected), list(rejected,(li,[reason,count]) => li.append(el('span', reason + ': ' + fmt(count)))));
      }
      if (canRetry(row)) card.append(button(t.retryImport, () => retry(row.day)));
      else if (row.status === 'Incomplete' && row.attempts >= 4) card.append(el('p',t.retriesExhausted,'muted'));
      return card;
    });
  };
  function retry(day) {
    if (signal?.aborted || locked || !window.confirm(t.retryConfirm(day))) return;
    void imports.run(() => imports.write(checked(retryRequest(day)).path, { method:'POST' }, loadImports,
      result => t.retryResult(m.importStatuses[result.status] ?? '—')));
  }
  imports.fields.append(form(() => imports.run(loadImports), range, submit(t.filter)), imports.rows,
    el('p',t.retryHelp,'muted'), form(() => retry(retryDay.input.value), retryDay.box, submit(t.retryImport)));

  // Опашката: статус, оригинални продукти и мотиви при отказ от API.
  const reviews = section(m.reviewQueue);
  const reviewFilter = selectField('admin-review-status',t.reviewStatus,
    [['',t.all],...Object.entries(t.reviewStatuses)],'Pending');
  const loadReviews = async () => {
    const rows = await request(checked(reviewQuery(reviewFilter.input.value)).path);
    if (signal?.aborted || locked) return;
    outputRows(reviews.rows, rows, t.reviewEmpty, row => {
      const card = record(m.similarity + ': ' + fmt(row.sim * 100) + '%');
      card.append(el('p',m.status + ': ' + (t.reviewStatuses[row.status] ?? '—'),'muted'));
      const pair = el('div',null,'admin-product-pair');
      for (const [i,product] of [row.a,row.b].entries()) {
        const detail = el('div');
        detail.append(el('strong', t.product + ' ' + (i+1)), facts([
          [t.product,product.name],[t.chain,product.chain],[m.productId,fmt(product.chainProductId)],
          [t.quantity,fmt(product.qty)],[t.unit,product.unit],
        ])); pair.append(detail);
      }
      card.append(pair);
      if (row.status === 'Pending') {
        const actions = el('div',null,'row');
        const decide = confirm => {
          if (signal?.aborted || locked || !window.confirm(t.confirmDecision(confirm))) return;
          const decision = checked(reviewDecision(row.id,confirm));
          void reviews.run(() => reviews.write(decision.path,{method:'POST',body:decision.body},loadReviews,
            result => t.reviewResult(t.reviewStatuses[result.status] ?? '—')));
        };
        actions.append(button(t.confirmReview,()=>decide(true),null),button(t.rejectReview,()=>decide(false)));
        card.append(actions);
      }
      return card;
    });
  };
  reviews.fields.append(form(() => reviews.run(loadReviews),reviewFilter.box,submit(t.filter)),
    el('p',t.reviewLimit,'muted'),reviews.rows);

  // Обектите без координати – по подразбиране 2 (ненамерен), с филтър и за чакащи.
  const stores = section(m.storesNoGeo);
  const geoFilter = selectField('admin-store-status',t.geoFilter,[
    ['2',t.geoStatuses.NotFound],['0',t.geoStatuses.Pending],['1',t.geoStatuses.Found],['',t.all],
  ],'2');
  const loadStores = async () => {
    const rows = await request(checked(storeQuery(geoFilter.input.value)).path);
    if (signal?.aborted || locked) return;
    outputRows(stores.rows, rows, t.storesEmpty, row => {
      const card = record(row.chain);
      card.append(facts([
        [t.storeName,row.kzpObjectName],[t.ekatte,row.ekatte],
        [m.status,t.geoStatuses[normalizedGeo(row.geoStatus)] ?? '—'],
        [t.coordinates,row.lat == null || row.lon == null ? '—' : fmt(row.lat) + ', ' + fmt(row.lon)],
      ])); return card;
    });
  };
  stores.fields.append(form(() => stores.run(loadStores),geoFilter.box,submit(t.filter)),stores.rows);

  // Показваме цената от /defaults, записваме единствено priceEur и прочитаме обратно.
  const fuel = section(m.fuelPrice), price = field('admin-fuel-price',t.newFuel,'text',
    { inputMode:'decimal',required:true,placeholder:'1,35' });
  const loadFuel = async () => {
    const data = await request('/api/settings/defaults');
    if (signal?.aborted || locked) return;
    fuel.rows.replaceChildren(facts([[t.currentFuel,money(data.fuelPriceEur) + ' / л']]));
    price.input.value = String(data.fuelPriceEur);
  };
  const saveFuel = () => fuel.run(async () => {
    const { body } = checked(fuelBody(price.input.value));
    return fuel.write('/api/admin/settings/fuel-price',{ method:'PUT',body },loadFuel,()=>t.fuelSaved);
  });
  fuel.fields.append(fuel.rows,form(saveFuel,price.box,el('p',t.fuelHelp,'muted'),submit(t.saveFuel)),
    button(m.refresh,()=>fuel.run(loadFuel)));

  await Promise.all([imports.run(loadImports),reviews.run(loadReviews),stores.run(loadStores),fuel.run(loadFuel)]);
}
