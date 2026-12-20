// Чиста логика за локална чернова и REST payload; сървърът остава авторитетен.
export const MAX_ITEMS = 20;
export const MAX_QTY = 99999.999;
const supported = new Set(['кг', 'л', 'бр']);
const unit = value => String(value ?? '').trim();
const positiveId = value => Number.isSafeInteger(value) && value > 0 && value <= 2147483647;
export function itemKey(item) { return item.anyEquivalent ? `group:${item.canonicalId}` : `chain:${item.chainProductId}`; }
export function wholeQuantity(item) { return !item.anyEquivalent || unit(item.unit) === 'бр'; }
export function itemLabel(item) { return item.productName || `№${item.canonicalId ?? item.chainProductId}`; }
export function quantityUnit(item) { return item.anyEquivalent ? unit(item.unit) : 'оп'; }
export function draftFromList(list) {
  return { id: list.id, name: list.name, version: list.version, items: list.items.map(i => ({ ...i })) };
}
export function permissions(list, userId) {
  const membership = list.members.find(m => m.userId === userId);
  return { edit: !!membership, manage: membership?.isOwner === true, leave: !!membership && !membership.isOwner };
}
// Тестовата верига е за история на цените, не за оптимизация.
export function shoppingCatalog(products, mockMode = false) {
  return products.map(product => ({
    ...product,
    offers: (product.offers ?? []).filter(offer => mockMode || !offer.isTestData),
  })).filter(product => product.offers.length > 0);
}
export function catalogChoices(product) {
  if (!positiveId(product.productId)) return [];
  const choices = [];
  const u = unit(product.unit);
  if (supported.has(u)) choices.push({ canonicalId: product.productId, chainProductId: null,
    anyEquivalent: true, qty: 1, productName: product.name, unit: u, groupId: product.productId });
  const ids = new Set();
  for (const offer of product.offers ?? []) {
    if (!positiveId(offer.chainProductId) || ids.has(offer.chainProductId)) continue;
    ids.add(offer.chainProductId);
    choices.push({ canonicalId: null, chainProductId: offer.chainProductId, anyEquivalent: false,
      qty: 1, productName: product.name, unit: 'оп', groupId: product.productId, chainName: offer.chain,
      offerPrice: offer.promoPrice ?? offer.price });
  }
  return choices;
}
function groupOf(item) { return item.anyEquivalent ? item.canonicalId : item.groupId; }
export function itemConflict(items, item) {
  if (items.some(other => itemKey(other) === itemKey(item))) return 'DUPLICATE_ITEM';
  const group = groupOf(item);
  if (positiveId(group) && items.some(other => other.anyEquivalent !== item.anyEquivalent && groupOf(other) === group))
    return 'CONFLICTING_ITEMS';
  if (items.length >= MAX_ITEMS) return 'TOO_MANY_ITEMS';
  return null;
}
export function quantityValid(item) {
  const q = Number(item.qty);
  return ['string', 'number'].includes(typeof item.qty) && String(item.qty).trim() !== '' && Number.isFinite(q) && q > 0 && q <= MAX_QTY &&
    Math.round(q * 1000) / 1000 === q && (!wholeQuantity(item) || Number.isInteger(q));
}
export function validateDraft(draft) {
  if (typeof draft.name !== 'string' || !draft.name.trim()) return { errorCode: 'INVALID_LIST_NAME' };
  if (!Number.isInteger(draft.version) || draft.version < 0 || draft.version > 4294967295) return { errorCode: 'INVALID_VERSION' };
  if (!Array.isArray(draft.items)) return { errorCode: 'INVALID_ITEMS' };
  if (draft.items.length > MAX_ITEMS) return { errorCode: 'TOO_MANY_ITEMS' };
  const previous = [];
  for (const item of draft.items) {
    if (!item || typeof item.anyEquivalent !== 'boolean' || (item.anyEquivalent
        ? !positiveId(item.canonicalId) || item.chainProductId != null
        : !positiveId(item.chainProductId) || item.canonicalId != null)) return { errorCode: 'INVALID_ITEM' };
    if (item.anyEquivalent && unit(item.unit) && !supported.has(unit(item.unit))) return { errorCode: 'INVALID_EQUIVALENT' };
    if (!quantityValid(item)) return { errorCode: 'INVALID_QUANTITY' };
    const conflict = itemConflict(previous, item);
    if (conflict) return { errorCode: conflict };
    previous.push(item);
  }
  return { payload: { name: draft.name.trim(), version: draft.version, items: draft.items.map(i => ({
    canonicalId: i.canonicalId ?? null, chainProductId: i.chainProductId ?? null, anyEquivalent: i.anyEquivalent, qty: Number(i.qty),
  })) } };
}
export function conflictCurrent(error, listId) {
  const current = error?.body?.current;
  if (error?.status !== 409 || !current || current.id !== listId || typeof current.name !== 'string' ||
      !Array.isArray(current.items) || !Array.isArray(current.members) || !Number.isInteger(current.version)) return null;
  return current;
}
