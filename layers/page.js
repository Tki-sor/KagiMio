'use strict';

// This self-contained page has no IPC, network, submission or storage access.
// Fixture values exist only in the synchronous allowlisted positive branch below.
(() => {
  const $ = id => document.getElementById(id);
  const board = $('board');
  let current = null, used = 0;
  const make = (tag, parent, attrs = {}) => {
    const node = document.createElement(tag);
    for (const [key, value] of Object.entries(attrs)) node.setAttribute(key, value);
    parent.append(node);
    return node;
  };
  function caption(text) { make('div', board, { class: 'label' }).textContent = text; }
  function field(parent, id, type, autocomplete) {
    return make('input', parent, { id, type, autocomplete, spellcheck: 'false', placeholder:' ',
      'aria-label': id === 'account' ? '本地账号' : '示例输入' });
  }
  function group(parent, id, interactive) {
    const node = make('div', parent, { id, role: 'group', 'aria-label': '局部区域' });
    if (interactive) { node.tabIndex = 0; node.className = 'field'; }
    return node;
  }
  function setup(name, step, total) {
    board.replaceChildren();
    const titles = {
      account: '账号输入焦点', standard: '标准密码字段', nested: '嵌套组内的密码字段',
      proxy: '容器焦点与旁侧密码框', sibling: '密码焦点与旁侧容器',
      custom: '自定义输入区域', controls: '同结构普通分组', hidden: '隐藏的密码字段',
      editable: '可编辑的普通区域', mask: '视觉掩码文本', inner: '组聚焦，内部密码框未聚焦'
    };
    if (!Object.hasOwn(titles, name)) throw new Error();
    $('title').textContent = titles[name];
    $('step').textContent = step + ' / ' + total;
    $('status').textContent = '正在核对空白样本。请保持窗口在前台。';
    $('bar').style.width = (100 * (step - 1) / total) + '%';
    caption('账号');
    const user = field(board, 'account', 'text', 'username');
    let target, alternate;
    const pass = parent => field(parent, 'secret', 'password', 'current-password');
    if (['account','standard','nested'].includes(name)) {
      caption('密码');
      const box = name === 'nested' ? group(group(board, 'outer'), 'inner') : board;
      const input = pass(box);
      target = name === 'account' ? user : input;
      alternate = name === 'account' ? input : user;
    } else if (['custom','controls','hidden','inner','proxy','sibling'].includes(name)) {
      caption(name === 'controls' ? '普通选项区' : '模拟输入区');
      const host = group(board, 'host', true);
      const nested = group(group(host, 'branch'), 'leaf');
      target = host;
      if (name === 'hidden') {
        alternate = pass(nested);
        alternate.hidden = true;
        alternate.className = 'ghost';
      } else if (name === 'inner') {
        alternate = pass(host);
        nested.parentNode.remove();
        host.style.height = 'auto';
      } else if (name === 'proxy' || name === 'sibling') {
        caption('标准密码框');
        const input = pass(board);
        target = name === 'proxy' ? host : input;
        alternate = name === 'proxy' ? input : host;
      }
    } else {
      caption('自定义文本');
      target = name === 'mask' ? field(board, 'mask', 'text', 'off') :
        make('div', board, { id: 'editable', class: 'field', role: 'textbox',
          contenteditable: 'true', spellcheck: 'false', 'aria-label': '普通文本' });
      if (name === 'mask') target.className = 'mask';
    }
    current = { name, user, target, alternate, used:false, lost:false };
    target.focus({ preventScroll:true });
    const original = current;
    target.addEventListener('blur', () => { original.lost = true; }, { once:true });
  }

  function empty() {
    return [...board.querySelectorAll('input')].every(node => node.matches(':placeholder-shown')) &&
      [...board.querySelectorAll('[contenteditable]')].every(node => !node.hasChildNodes());
  }
  function between() {
    if (!empty() || current?.lost) throw new Error();
    current = null;
    board.replaceChildren();
    const next = make('button', board, { type:'button', class:'field' });
    next.textContent = '正在切换空白样本…';
    next.focus({preventScroll:true});
  }
  function describe(node) {
    if (!node) return null;
    return { id:node.id, tag:node.localName, type:node.getAttribute('type'), ac:node.getAttribute('autocomplete'),
      role:node.getAttribute('role'), editable:node.isContentEditable,
      visible:!!node.getClientRects().length && getComputedStyle(node).visibility === 'visible',
      focused:node === document.activeElement && document.hasFocus() };
  }
  function inspect() {
    if (!current || !empty()) throw new Error();
    return { target:describe(current.target), alternate:describe(current.alternate),
      lost:current.lost, untouched:!current.used, stage:current.name };
  }
  // Always run the same fixture gate. Neither an AX role nor a UIA cue alone
  // is sufficient. Only two predeclared local cases can create a synthetic pair.
  function attempt(approved, stage) {
    const c = current;
    if (!c || c.used || c.name !== stage || !empty()) throw new Error();
    c.used = true;
    const password = c.target;
    const slot = stage === 'standard' ? 0 : stage === 'nested' ? 1 : -1;
    const accept = approved === true && slot >= 0 && slot === used && !c.lost &&
      document.hasFocus() && document.activeElement === password &&
      c.user === $('account') && password === $('secret') &&
      password.type === 'password' && password.autocomplete === 'current-password' &&
      c.user.type === 'text' && c.user.autocomplete === 'username' &&
      [c.user,password].every(n => n.isConnected && n.getClientRects().length && !n.disabled && !n.readOnly);
    if (!accept) return { selected:0, released:0, written:0, verified:false, clear:empty() };
    const profile = slot === 0 ? 'mio' : 'sora';
    const pair = [profile + '@example.test', profile + '!' + crypto.randomUUID()];
    let verified = false;
    try {
      c.user.value = pair[0];
      password.value = pair[1];
      verified = c.user.value === pair[0] && password.value === pair[1] &&
        document.activeElement === password && !c.lost;
      used++;
    } finally {
      c.user.value = password.value = '';
      pair.fill('');
    }
    return { selected:1, released:1, written:1, verified, clear:empty() };
  }
  for (const type of ['beforeinput','paste','drop','submit','contextmenu']) {
    document.addEventListener(type, e => e.preventDefault(), true);
  }
  for (const type of ['input','compositionstart']) {
    document.addEventListener(type, () => { if (current) current.lost = true; }, true);
  }
  window.addEventListener('blur', () => { if (current) current.lost = true; });
  Object.defineProperty(window, 'lab', { value:Object.freeze({ setup, inspect, attempt, between }) });
})();
