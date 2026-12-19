import { api, ApiError, mockMode } from './api.js';
import { messages as m } from './messages.bg.js';
import { el } from './ui.js';

// Сървърът е единственият източник на информация за истинската сесия.
// Никога не пазим пароли, роли или токени в localStorage/sessionStorage.
export async function getSession() {
  const session = await api('/api/auth/me');
  if (!session || typeof session.isAuthenticated !== 'boolean' ||
      typeof session.isAdmin !== 'boolean' ||
      (session.isAuthenticated && (typeof session.userId !== 'string' ||
        typeof session.userName !== 'string' || !session.userId || !session.userName)) ||
      (!session.isAuthenticated && (session.isAdmin || session.userId !== null || session.userName !== null))) {
    throw new ApiError(200, null, m.invalidResponse);
  }
  return session;
}

export const login = (userName, password) => api('/api/auth/login', {
  method: 'POST', body: { userName: userName.trim(), password },
});
export const register = (userName, email, password) => api('/api/auth/register', {
  method: 'POST', body: { userName: userName.trim(), email: email.trim(), password },
});
export const logout = () => api('/api/auth/logout', { method: 'POST' });

export function viewAccess(name, session) {
  if (name === 'product') return 'allowed';
  if (!session) return 'unknown';
  if (!session.isAuthenticated) return 'login';
  if (name === 'admin' && !session.isAdmin) return 'forbidden';
  return 'allowed';
}

function field(label, name, type, autocomplete) {
  const wrap = el('div');
  const input = el('input');
  input.name = name;
  input.id = `auth-${name}`;
  input.type = type;
  input.autocomplete = autocomplete;
  input.required = true;
  const caption = el('label', label);
  caption.htmlFor = input.id;
  wrap.append(caption, input);
  return { wrap, input };
}

function button(label, fn, secondary = false) {
  const result = el('button', label, secondary ? 'secondary' : null);
  result.type = 'button';
  result.addEventListener('click', fn);
  return result;
}

export function mountAuth(root, onSession) {
  let session = null;
  let busy = false;
  let mode = '';
  let problem = '';
  let notice = '';
  let lastRecovery = -Infinity;

  function publish(next) {
    const changed = session?.isAuthenticated !== next?.isAuthenticated ||
      session?.userId !== next?.userId || session?.userName !== next?.userName ||
      session?.isAdmin !== next?.isAdmin;
    session = next;
    if (changed) onSession(session);
  }

  function open(nextMode) {
    if (busy || !session || session.isAuthenticated) return;
    mode = nextMode;
    problem = '';
    notice = '';
    render();
    root.querySelector('#auth-userName')?.focus();
  }

  function render() {
    root.replaceChildren();
    root.setAttribute('aria-busy', String(busy));
    const row = el('div', null, 'row');
    root.append(row);
    if (busy) {
      row.append(el('p', m.auth.checking));
    } else if (!session) {
      row.append(el('p', m.auth.cannotCheck), button(m.auth.retry, refresh, true));
    } else if (session.isAuthenticated) {
      row.append(el('p', m.auth.signedIn(session.userName), 'auth-title'),
        el('span', session.isAdmin ? m.auth.roleAdmin : m.auth.roleUser, 'auth-help'),
        button(m.auth.logout, () => change('logout'), true));
    } else {
      row.append(el('p', m.auth.guest), button(m.auth.login, () => open('login'), mode !== 'login'),
        button(m.auth.register, () => open('register'), mode !== 'register'));
      if (mockMode) {
        const help = el('p', m.auth.mockHelp, 'auth-help auth-notice');
        root.append(help);
      }
      if (mode) renderForm();
    }
    if (problem) {
      const alert = el('p', problem, 'error');
      alert.setAttribute('role', 'alert');
      root.append(alert);
    } else if (notice) {
      const status = el('p', notice, 'auth-notice');
      status.setAttribute('role', 'status');
      root.append(status);
    }
  }

  function renderForm() {
    const registering = mode === 'register';
    const form = el('form', null, 'auth-form');
    form.setAttribute('aria-label', registering ? m.auth.register : m.auth.login);
    const name = field(m.auth.userName, 'userName', 'text', 'username');
    const email = registering ? field(m.auth.email, 'email', 'email', 'email') : null;
    const pass = field(m.auth.password, 'password', 'password', registering ? 'new-password' : 'current-password');
    form.append(name.wrap);
    if (email) form.append(email.wrap);
    form.append(pass.wrap);
    if (registering) {
      const help = el('p', m.auth.passwordHelp, 'auth-help');
      help.id = 'auth-password-help';
      pass.input.setAttribute('aria-describedby', help.id);
      pass.input.minLength = 6;
      form.append(help);
    }
    const actions = el('div', null, 'row');
    const submit = el('button', registering ? m.auth.register : m.auth.login);
    submit.type = 'submit';
    actions.append(submit, button(m.auth.cancel, () => {
      mode = ''; problem = ''; render();
    }, true));
    form.append(actions);
    form.addEventListener('submit', event => {
      event.preventDefault();
      if (busy) return;
      if (!name.input.value.trim() || !pass.input.value || (email && !email.input.value.trim())) {
        problem = m.auth.invalidForm; render(); return;
      }
      const data = { userName: name.input.value, password: pass.input.value, email: email?.input.value };
      pass.input.value = '';
      void change(registering ? 'register' : 'login', data);
    });
    root.append(form);
  }

  async function refresh() {
    if (busy) return;
    busy = true;
    problem = '';
    notice = '';
    render();
    try { publish(await getSession()); }
    catch (error) { publish(null); problem = error.message || m.auth.cannotCheck; }
    finally { busy = false; render(); }
  }

  async function change(action, data = {}) {
    if (busy) return;
    busy = true;
    problem = '';
    notice = '';
    // Веднага скриваме предишните лични данни, докато се сменя сесията.
    publish(null);
    render();
    lastRecovery = -Infinity;
    let completed = false;
    try {
      if (action === 'login') await login(data.userName, data.password);
      else if (action === 'register') await register(data.userName, data.email, data.password);
      else await logout();
      completed = true;
    } catch (error) {
      problem = error.message || m.unknownError;
    } finally { data.password = ''; }
    try {
      const current = await getSession();
      publish(current);
      if (completed) {
        if (current.isAuthenticated !== (action !== 'logout')) {
          problem = m.auth.sessionMismatch;
        } else {
          mode = '';
          notice = action === 'login' ? m.auth.loggedIn : action === 'register' ? m.auth.registered : m.auth.loggedOut;
        }
      }
    } catch (error) {
      publish(null);
      problem = problem || error.message || m.auth.cannotCheck;
    } finally { busy = false; render(); }
  }

  // Изтекла или сменена сесия: заявките пак минават през сървърната авторизация.
  function invalidate() {
    if (busy) return;
    publish(null);
    // Ако защитен endpoint отказва достъп дори след проверка, не въртим заявки.
    const now = Date.now();
    if (now - lastRecovery < 2000) {
      problem = m.auth.cannotCheck;
      notice = '';
      render();
      return;
    }
    lastRecovery = now;
    void refresh();
  }

  render();
  return { refresh, invalidate, openLogin: () => open('login') };
}
