'use strict';

const { app, BrowserWindow } = require('electron');
const path = require('node:path');
const { pathToFileURL } = require('node:url');
const net = require('node:net');
const { once } = require('node:events');
const { createInterface } = require('node:readline');
const { setTimeout: delay } = require('node:timers/promises');
const pipe = process.env.KAGIMIO_LAYER_PIPE;
delete process.env.KAGIMIO_LAYER_PIPE;
if (!/^\\\\\.\\pipe\\KagiMio-Layers-[0-9a-f]{32}$/.test(pipe || '') ||
    process.argv.length !== 2 || path.resolve(process.argv[1]) !== __filename ||
    process.versions.electron !== '45.8.2') process.exit(2);
const output = path.resolve(__dirname, '../bin/layers');
const profile = process.env.KAGIMIO_LAYER_PROFILE;
delete process.env.KAGIMIO_LAYER_PROFILE;
if (!profile || path.dirname(profile) !== output || !/^isolated-[a-f0-9]{32}$/.test(path.basename(profile))) process.exit(2);
for (const key of ['userData', 'sessionData', 'crashDumps']) app.setPath(key, profile);
for (const flag of ['disable-background-networking','disable-component-update','disable-sync',
  'disable-domain-reliability','no-first-run','disable-breakpad','disable-logging']) app.commandLine.appendSwitch(flag);
app.commandLine.appendSwitch('host-resolver-rules', 'MAP * ~NOTFOUND');
const url = name => pathToFileURL(path.join(__dirname, name)).href;
const page = url('index.html');
const socket = net.createConnection(pipe);
const lines = createInterface({ input:socket, crlfDelay:Infinity });
const socketReady = once(socket, 'connect');
const scenes = ['account','standard','nested','proxy','sibling','inner','custom','controls','hidden','editable','mask'];
const demo = new Set(['standard','nested']);
let win, web, stopped = false, phase = 'startup', stage = 'offline', lost = false;
let passed = 0, releases = 0;
const requireState = ok => { if (!ok) throw new Error(); };
const log = text => process.stdout.write(text + '\n');
const active = () => !stopped && win && !win.isDestroyed() && win.isFocused() && web.isFocused() && web.getURL() === page;
function end(code) {
  if (stopped) return;
  stopped = true;
  if (code) log('FAIL stage=' + stage + ' phase=' + phase);
  lines.close();
  socket.destroy();
  if (win && !win.isDestroyed()) win.destroy();
  app.exit(code);
}
app.on('window-all-closed', () => { if (!stopped) end(1); });
process.on('uncaughtException', () => end(1));
process.on('unhandledRejection', () => end(1));
socket.on('error', () => end(1));

async function rpc(method, ...args) {
  requireState(active() && !lost);
  const script = 'window.lab.' + method + '(...' + JSON.stringify(args) + ')';
  return web.executeJavaScript(script);
}
async function sample() {
  requireState(active() && !lost);
  const reply = once(lines, 'line');
  socket.write('SAMPLE\n');
  const [text] = await reply;
  requireState(text.length < 1200 && active() && !lost);
  const data = JSON.parse(text);
  requireState(['ok','multiple','unready','changed','background','error'].includes(data.status));
  return data;
}
const bit = value => value == null ? '?' : (+value).toString();
function observed(ui) {
  return (ui.status === 'ok' && ui.focused === 1 && !ui.rootCount) ||
    (ui.status === 'multiple' && ui.focused === 2 && ui.rootCount === 1);
}
function uia(data) {
  if (!observed(data)) {
    if (!data.reason) return data.status;
    return [data.status,data.reason,data.roots,data.roles,data.focused,data.focusedEdits,data.documents,
      data.edits,data.passwords,data.uncertain].join('/');
  }
  return [data.status,data.role,data.edits,data.passwords,data.focused,data.focusedEdits,data.marked,data.legacy,
    data.legacyAvailable,data.visible,data.enabled,data.editable,data.groups,data.groupEdits,data.uncertain,
    data.visibilityUnknown,data.hidden,data.legacyProtected,data.rootCount,data.rootMarked,data.rootLegacy,
    data.rootVisible,data.rootLegacyAvailable].map(x => x == null ? '?' : x).join('/');
}
async function waitUIA() {
  const start = Date.now();
  let result, early = { unready:0, changed:0 };
  do {
    result = await sample();
    if (!['changed','unready'].includes(result.status)) break;
    early[result.status]++;
    await delay(160);
  } while (Date.now() - start < 4500);
  log('UIA ' + (phase === 'transition' ? 'separator-before-' : '') + stage + ' ' +
    uia(result) + ' early=' + early.unready + '/' + early.changed);
  return result;
}

// Only partial AX nodes of the current fixture, while every input is empty.
// No AX node value, names or full trees are logged or compared.
async function inspectAX(root, meta) {
  if (!meta) return null;
  requireState(['host','account','secret','mask','editable'].includes(meta.id));
  const send = (command, params) => web.debugger.sendCommand(command, params);
  const { nodeId } = await send('DOM.querySelector', { nodeId:root, selector:'#' + meta.id });
  requireState(nodeId > 0);
  const { node } = await send('DOM.describeNode', { nodeId, depth:0 });
  const { nodes } = await send('Accessibility.getPartialAXTree', { nodeId, fetchRelatives:false });
  const same = nodes.filter(n => n.backendDOMNodeId === node.backendNodeId);
  if (same.length === 0 && !meta.visible) return { role:'omitted', ignored:null };
  requireState(same.length === 1);
  const ax = same[0];
  const property = key => ax.properties?.find(p => p.name === key)?.value?.value ?? null;
  const role = ax.role?.value;
  const editable = property('editable');
  const flag = key => typeof property(key) === 'boolean' ? property(key) : null;
  return { role:['textbox','group','none','generic'].includes(role) ? role : 'other',
    ignored:ax.ignored, focused:flag('focused'), editable:['plaintext','richtext'].includes(editable) ? editable : null,
    protected:flag('protected'), backend:node.backendNodeId };
}
async function axPair(meta) {
  const { root } = await web.debugger.sendCommand('DOM.getDocument', { depth:0 });
  return [await inspectAX(root.nodeId, meta.target), await inspectAX(root.nodeId, meta.alternate)];
}
function trace(meta, ax) {
  if (!meta) return '-';
  const dom = [meta.tag,meta.type || meta.role || '-',meta.ac || '-',bit(meta.visible),bit(meta.focused)].join('/');
  return dom + ' AX=' + [ax.role,bit(ax.ignored),bit(ax.focused),ax.editable || '?',bit(ax.protected)].join('/');
}
function checkBlank(meta, name) {
  requireState(meta.stage === name && meta.untouched && !meta.lost && meta.target.focused && meta.target.visible &&
    !meta.alternate?.focused);
}
function checkCase(name, dom, ax, ui) {
  const [focus, paired] = ax;
  const isGroup = ['proxy','inner','custom','controls','hidden'].includes(name);
  const passwordTarget = demo.has(name) || name === 'sibling';
  const visiblePassword = passwordTarget || ['account','proxy','inner'].includes(name);
  requireState(focus.focused === true && focus.ignored === false &&
    (!paired || paired.focused !== true) && observed(ui) &&
    ui.visible === 1 && ui.enabled === 1 && ui.documents === 1);
  if (isGroup) {
    requireState(dom.target.role === 'group' && focus.role === 'group' && ui.role === 'Group' &&
      ui.focusedEdits === 0 && ui.marked === 0);
    if (ui.groups != null || ui.groupEdits != null)
      requireState(ui.groups === (name === 'inner' ? 0 : 2) && ui.groupEdits === +(name === 'inner'));
  } else {
    requireState(focus.role === 'textbox' && focus.editable && ui.role === 'Edit' && ui.focusedEdits === 1);
  }
  if (name === 'hidden') {
    requireState(dom.alternate.type === 'password' && !dom.alternate.visible &&
      (paired.ignored === true || paired.role === 'omitted'));
  }
  if (['proxy','inner','account'].includes(name)) {
    requireState(dom.alternate.type === 'password' && dom.alternate.visible &&
      paired.role === 'textbox' && paired.ignored === false);
  }
  if (!['mask','editable'].includes(name)) {
    requireState(ui.edits === (visiblePassword ? 2 : 1) && ui.passwords === +visiblePassword &&
      ui.marked === +passwordTarget);
  }
}
async function runCase(name, index, baseline = false) {
  stage = (baseline ? 'pre-' : '') + name;
  if (index > 0 && !baseline) {
    phase = 'transition';
    await rpc('between');
    await delay(100);
    const separator = await waitUIA();
    requireState(observed(separator) && separator.role === 'Button' &&
      separator.edits === 0 && separator.passwords === 0);
  }
  phase = 'empty-form';
  await rpc('setup', name, index + 1, scenes.length);
  await delay(175);
  phase = 'DOM-empty';
  const dom = await rpc('inspect');
  phase = 'DOM-focus';
  checkBlank(dom,name);
  if (baseline) {
    phase = 'pre-UIA';
    const control = await waitUIA();
    requireState(observed(control) || ['unready','changed'].includes(control.status));
    return;
  }
  phase = 'attach-local';
  requireState(!web.debugger.isAttached());
  web.debugger.attach('1.3');
  let ax, ui;
  try {
    phase = 'enable-AX';
    await web.debugger.sendCommand('DOM.enable');
    await web.debugger.sendCommand('Accessibility.enable');
    phase = 'AX-node';
    ax = await axPair(dom);
    log('DOM ' + name + ' ' + trace(dom.target,ax[0]) + ' alternate=' + trace(dom.alternate,ax[1]));
    phase = 'read-UIA';
    ui = await waitUIA();
    phase = 'same-target';
    const after = await rpc('inspect');
    checkBlank(after,name);
    requireState(JSON.stringify(after) === JSON.stringify(dom) &&
      JSON.stringify(await axPair(after)) === JSON.stringify(ax));
    phase = 'contract';
    checkCase(name,dom,ax,ui);
  } finally {
    if (web.debugger.isAttached()) web.debugger.detach();
  }
  phase = 'local-fixture';
  requireState(!web.debugger.isAttached() && active());
  // A stable root + field is a measurement only, never a unique UIA target.
  // The independent in-page self-test uses no UIA handle or external writer.
  const localOnly = demo.has(name) && dom.target.type === 'password' && dom.target.ac === 'current-password' &&
    dom.alternate?.ac === 'username' && dom.alternate.visible && ax[0].role === 'textbox' &&
    ax[0].focused === true && ax[0].protected !== false && ax[1]?.role === 'textbox' && !ax[1].ignored;
  const test = await rpc('attempt',localOnly,name);
  requireState(test.selected === +demo.has(name) && test.released === +demo.has(name) &&
    test.written === +demo.has(name) && test.verified === demo.has(name) && test.clear);
  passed++;
  releases += test.released;
  log('PASS ' + name + ' local-only selected=' + test.selected + ' pairs=' + test.written + ' clear=1 external=0');
}

async function start() {
  await Promise.all([app.whenReady(), socketReady]);
  phase = 'local-window';
  win = new BrowserWindow({ width:575, height:535, useContentSize:true, resizable:false,
    show:false, backgroundColor:'#f7faff', webPreferences:{
      sandbox:true, contextIsolation:true, nodeIntegration:false, spellcheck:false, devTools:false,
      partition:'layers-local-only', backgroundThrottling:true
    } });
  win.removeMenu();
  web = win.webContents;
  web.setWindowOpenHandler(() => ({ action:'deny' }));
  web.session.setPermissionRequestHandler((_w,_p,done) => done(false));
  web.session.setPermissionCheckHandler(() => false);
  web.session.webRequest.onBeforeRequest((request,done) => done({ cancel:![page,url('page.js')].includes(request.url) }));
  web.on('will-navigate',e => e.preventDefault());
  web.on('will-attach-webview',e => e.preventDefault());
  web.on('before-input-event',(e,input) => { if (input.type === 'keyDown') e.preventDefault(); });
  await win.loadURL(page);
  win.show();
  phase = 'foreground';
  const launch = Date.now();
  log('LAB local Electron ' + process.versions.electron + ' Chromium ' + process.versions.chrome);
  await delay(400);
  if (!active()) log('WAIT click the blank area of the local KagiMio experiment. Do not type.');
  while (!active() && Date.now() - launch < 90000) await delay(125);
  requireState(active());
  win.on('blur', () => { lost = true; });
  log('FOREGROUND confirmed after ' + (Date.now() - launch) + 'ms');
  await runCase('standard',0,true);
  await runCase('custom',0,true);
  for (const [index,name] of scenes.entries()) await runCase(name,index);
  phase = 'completion';
  requireState(passed === 11 && releases === 2 && active() && !lost);
  const reply = once(lines,'line');
  socket.write('DONE\n');
  const [completion] = await reply;
  requireState(JSON.parse(completion).status === 'done');
  log('PASS 11/11. Two local selections verified and cleared. No external writes.');
  end(0);
}
start().catch(() => end(1));
