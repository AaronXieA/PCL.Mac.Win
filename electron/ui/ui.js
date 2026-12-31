'use strict';
const api = window.launcher;
const nav = document.querySelector('#nav'), sidebar = document.querySelector('#sidebar');
const content = document.querySelector('#content'), status = document.querySelector('#status');
const dialog = document.querySelector('#dialog'), dialogBody = document.querySelector('#dialogBody');
let state, page = '启动', busy = false, versions = [], loaderVersions = [], projects = [], releases = [], javaVersions = [];
let target = '', provider = 'Modrinth', kind = 'mod', query = '';
const request = (op, args = {}) => api.request(op, args);
api.onProgress(message => { status.textContent = message; });
document.querySelector('#cancel').onclick = () => api.cancel();
function el(tag, text, cls) {
  const node = document.createElement(tag);
  if (text !== undefined && text !== null) node.textContent = String(text);
  if (cls) node.className = cls;
  return node;
}
function button(label, action, cls) {
  const b = el('button', label, cls);
  b.onclick = () => Promise.resolve().then(action).catch(error => { status.textContent = error.message; showMessage('错误', error.message); });
  return b;
}
function showMessage(title, message) {
  dialogBody.replaceChildren(el('h2', title), el('p', message), button('确定', () => dialog.close()));
  if (!dialog.open) dialog.showModal();
}
function confirmDialog(title, message) {
  return new Promise(resolve => {
    dialogBody.replaceChildren(el('h2', title), el('p', message));
    const row = el('div', null, 'row');
    row.append(button('确定', () => { dialog.close(); resolve(true); }, 'primary'),
      button('取消', () => { dialog.close(); resolve(false); }));
    dialogBody.append(row);
    dialog.oncancel = () => resolve(false);
    dialog.showModal();
  });
}
function select(items, value, label = x => x) {
  const node = el('select');
  for (const item of items) {
    const option = el('option', label(item)); option.value = String(typeof item === 'object' ? item.id ?? item.name ?? item.component : item);
    node.append(option);
  }
  if (value != null) node.value = value;
  return node;
}
function field(parent, label, value = '', type = 'text') {
  const l = el('label', label), input = el('input'); input.type = type; input.value = value ?? '';
  l.append(input); parent.append(l); return input;
}
function labelled(parent, label, node) { const l = el('label', label); l.append(node); parent.append(l); return node; }
function card(title) { const c = el('article', null, 'card'); if (title) c.append(el('h2', title)); content.append(c); return c; }
function row(parent, ...nodes) { const r = el('div', null, 'row'); r.append(...nodes); parent.append(r); return r; }
async function run(fn) {
  if (busy) throw new Error('已有任务正在运行');
  busy = true; document.body.classList.add('busy'); status.textContent = '正在处理…';
  try { const result = await fn(); status.textContent = '完成'; return result; }
  finally { busy = false; document.body.classList.remove('busy'); }
}
async function refresh() { state = await request('state'); target = state.settings.selectedInstance || state.instances[0]?.name || ''; }
async function reload() { await refresh(); render(); }
function navigate(next) { if (busy) return; page = next; render(); }
function render() {
  nav.replaceChildren(); sidebar.replaceChildren(); content.replaceChildren();
  for (const name of ['启动','下载','联机','设置','更多']) {
    nav.append(button(name, () => navigate(name), (page === name || name === '下载' && page === '资源' ? 'active' : '')));
  }
  sidebar.hidden = page !== '启动';
  if (page === '启动') return launchPage();
  content.append(el('h1', page));
  if (page === '下载') downloadPage();
  if (page === '资源') resourcePage();
  if (page === '联机') multiplayerPage();
  if (page === '设置') settingsPage();
  if (page === '更多') morePage();
}
function instanceSelect(parent) {
  return labelled(parent, '游戏实例', select(state.instances, target, x => x.name));
}
function launchPage() {
  const account = el('div', null, 'account');
  account.append(el('div', '▣', 'avatar'), el('div', state.settings.accountMode === '微软' ? state.settings.microsoftProfileName || '微软账号' :
    state.settings.accountMode === '第三方' ? state.yggName || '第三方账号' : state.settings.playerName),
    el('small', state.settings.accountMode + '账号 · 点击切换'));
  account.onclick = () => navigate('设置');
  const actions = el('div', null, 'launch-actions');
  const instance = state.instances.find(i => i.name === target) || state.instances[0];
  actions.append(button(instance ? '启动游戏 · ' + instance.name : '下载游戏', async () => {
    if (!instance) return navigate('下载');
    if (state.settings.accountMode === '离线' && !await confirmDialog('正版购买提醒', '当前使用离线账号。请支持 Minecraft Java 正版购买。是否继续？')) return;
    await run(() => request('launch', { instance: instance.name }));
  }, 'primary'));
  actions.append(button('实例选择', async () => {
    if (!state.instances.length) return navigate('下载');
    dialogBody.replaceChildren(el('h2', '实例选择'));
    const choice = select(state.instances, instance?.name, x => x.name); dialogBody.append(choice);
    row(dialogBody, button('选择', async () => {
      await run(() => request('saveSettings', { settings: { ...state.settings, selectedInstance: choice.value } }));
      dialog.close(); await reload();
    }), button('取消', () => dialog.close()));
    dialog.showModal();
  }), button('实例设置', () => navigate(instance ? '资源' : '下载')));
  sidebar.append(account, actions);
}
function downloadPage() {
  const c = card('游戏安装');
  const version = labelled(c, 'Minecraft 版本', select(versions, null, v => v.id));
  const name = field(c, '实例名称', '');
  const loader = labelled(c, '加载器', select(['原版','Fabric','Forge','NeoForge'], '原版'));
  const lv = labelled(c, 'Forge / NeoForge 版本', select(loaderVersions));
  const all = el('input'); all.type = 'checkbox';
  const label = el('label', '显示快照和历史版本 '); label.append(all); c.append(label);
  function fill() {
    const list = all.checked ? versions : versions.filter(v => v.type === 'release').slice(0, 100);
    const fresh = select(list, null, v => v.id); version.replaceChildren(...fresh.children);
    name.value = version.value;
  }
  fill(); all.onchange = fill; version.onchange = () => { name.value = version.value; lv.replaceChildren(); };
  loader.onchange = () => lv.replaceChildren();
  row(c, button('刷新版本', async () => { versions = await run(() => request('versions')); render(); }),
    button('获取加载器版本', async () => {
      loaderVersions = await run(() => request('loaderVersions', { loader: loader.value, version: version.value }));
      const fresh = select(loaderVersions); lv.replaceChildren(...fresh.children);
    }));
  row(c, button('安装实例', async () => {
    await run(() => request('install', { version: version.value, name: name.value, loader: loader.value, loaderVersion: lv.value }));
    await reload();
  }, 'primary'), button('导入整合包', async () => {
    const file = await api.chooseFile('import'); if (!file) return;
    await run(() => request('import', { file, name: name.value })); await reload();
  }));
  const resources = card('资源下载'); resources.append(button('搜索模组、资源包与整合包', () => navigate('资源')));
}
function resourcePage() {
  const c = card('资源搜索'), instance = instanceSelect(c);
  const source = labelled(c, '来源', select(['Modrinth','CurseForge'], provider));
  const type = labelled(c, '类型', select(['mod','resourcepack','shader','modpack'], kind));
  const input = field(c, '关键词', query);
  const project = labelled(c, '项目', select(projects, null, x => x.title));
  const release = labelled(c, '兼容版本', select(releases, null, x => x.name));
  const install = button('安装资源', async () => {
    const v = releases.find(x => x.id === release.value);
    const file = v?.files?.find(f => /\.(jar|zip)$/i.test(f.name));
    if (!file) throw new Error('请选择可安装版本');
    if (type.value === 'modpack') throw new Error('请先下载整合包，再从下载页面导入');
    await run(() => request('modInstall', { instance: instance.value, type: type.value, file }));
  }, 'primary');
  row(c, button('搜索', async () => {
    provider = source.value; kind = type.value; query = input.value; target = instance.value;
    projects = await run(() => request('search', { provider, type: kind, query }));
    releases = []; render();
  }), button('获取版本', async () => {
    const all = await run(() => request('modVersions', { project: project.value }));
    const inst = state.instances.find(i => i.name === instance.value);
    const loader = inst?.loader?.startsWith('Fabric') ? 'fabric' : inst?.loader?.startsWith('NeoForge') ? 'neoforge' :
      inst?.loader?.startsWith('Forge') ? 'forge' : '';
    releases = all.filter(v => v.gameVersions.includes(inst?.gameVersion) && (type.value !== 'mod' || v.loaders.includes(loader)));
    const fresh = select(releases, null, x => x.name); release.replaceChildren(...fresh.children);
  }), install);
  const manage = card('实例资源');
  row(manage, button('管理已安装资源', async () => {
    target = instance.value;
    const list = await run(() => request('modList', { instance: target }));
    const box = card('已安装资源');
    for (const file of list) row(box, el('span', file.name), button(file.disabled ? '恢复' : '停用', async () => {
      const rel = file.path.split(/[\\/]/).slice(-2).join('/');
      await run(() => request('modToggle', { instance: target, path: rel })); render();
    }));
  }), button('检查模组更新', async () => {
    target = instance.value;
    const updates = await run(() => request('checkMods', { instance: target }));
    if (!updates.length) return showMessage('模组更新', '没有兼容更新。');
    if (await confirmDialog('模组更新', updates.map(u => u.oldFile + ' → ' + u.newVersion).join('\n')))
      await run(() => request('applyMods', { instance: target, updates }));
  }), button('撤回更新', async () => {
    if (await confirmDialog('撤回更新', '恢复最近一次模组备份？')) await run(() => request('undoMods', { instance: instance.value }));
  }), button('导出整合包', async () => {
    const file = await api.chooseFile('export'); if (!file) return;
    const format = file.toLowerCase().endsWith('.mrpack') ? 'Modrinth' : 'CurseForge';
    await run(() => request('export', { instance: instance.value, file, format }));
  }));
}
function multiplayerPage() {
  const c = card('连接服务器'), instance = instanceSelect(c), server = field(c, '服务器地址');
  c.append(button('连接', async () => {
    if (!server.value || /\s/.test(server.value) || server.value.startsWith('-')) throw new Error('服务器地址无效');
    if (state.settings.accountMode === '离线' && !await confirmDialog('离线账号', '是否继续启动？')) return;
    await run(() => request('launch', { instance: instance.value, server: server.value }));
  }, 'primary'));
}
function settingsPage() {
  const c = card('启动器设置'), s = state.settings;
  const root = field(c, '游戏根目录', s.gameRoot), java = field(c, 'Java 可执行文件', s.javaPath);
  const memory = field(c, '内存 MB', s.memoryMb, 'number'), name = field(c, '离线玩家名称', s.playerName);
  const mode = labelled(c, '启动账号类型', select(['离线','微软','第三方'], s.accountMode));
  row(c, button('选择 Java', async () => { const f = await api.chooseFile('java'); if (f) java.value = f; }),
    button('查找 Java', async () => { const list = await run(() => request('javaFind')); if (list.length) java.value = list[0]; else showMessage('Java', '未找到 Java'); }),
    button('保存设置', async () => {
      await run(() => request('saveSettings', { settings: { ...s, gameRoot: root.value, javaPath: java.value,
        memoryMb: Number(memory.value), playerName: name.value, accountMode: mode.value } })); await reload();
    }, 'primary'));
  const j = card('Java 运行时'), list = labelled(j, 'Mojang Java', select(javaVersions, null, v => v.display));
  row(j, button('获取版本', async () => {
    javaVersions = await run(() => request('javaList')); const fresh = select(javaVersions, null, v => v.display); list.replaceChildren(...fresh.children);
  }), button('安装并选择', async () => {
    java.value = await run(() => request('javaInstall', { component: list.value }));
  }));
  const a = card('微软账号');
  a.append(el('p', s.microsoftProfileName || '未登录'));
  row(a, button('登录', async () => {
    const code = await run(() => request('msBegin'));
    if (!await confirmDialog('设备登录', '验证码 ' + code.code + '。确定后打开微软登录页面。')) return;
    await api.openLink(code.verificationUri);
    await run(() => request('msComplete')); await reload();
  }), button('退出', async () => { await run(() => request('msLogout')); await reload(); }),
  button('皮肤与披风', () => skinPage()));
  const y = card('第三方账号'), server = field(y, 'HTTPS 认证服务器'), user = field(y, '账号'), pass = field(y, '密码', '', 'password');
  row(y, button('登录', async () => {
    const profiles = await run(() => request('yggBegin', { server: server.value, username: user.value, password: pass.value })); pass.value = '';
    dialogBody.replaceChildren(el('h2', '选择角色'));
    const choice = select(profiles, null, p => p.name); dialogBody.append(choice);
    dialogBody.append(button('登录并启用', async () => {
      await run(() => request('yggSelect', { profile: profiles.find(p => p.id === choice.value) })); dialog.close(); await reload();
    })); dialog.showModal();
  }), button('移除账号', async () => { await run(() => request('yggLogout')); await reload(); }));
}
function skinPage() {
  content.replaceChildren(el('h1', '皮肤与披风'));
  const c = card('皮肤'), slim = el('input'); slim.type = 'checkbox';
  const label = el('label', '纤细模型 '); label.append(slim); c.append(label);
  c.append(button('上传 PNG', async () => { const file = await api.chooseFile('skin'); if (file) await run(() => request('skin', { file, slim: slim.checked })); }));
  const cape = card('披风'), choices = labelled(cape, '账号披风', select([]));
  row(cape, button('获取披风', async () => {
    const list = await run(() => request('caps')); const fresh = select(list, null, x => x.name); choices.replaceChildren(...fresh.children);
  }), button('启用', async () => run(() => request('cape', { id: choices.value }))),
  button('隐藏', async () => run(() => request('cape'))), button('返回设置', () => render()));
}
function morePage() {
  const c = card('关于');
  c.append(el('p', 'PCL.Mac.Win 是 PCL.Mac XE 的 Windows 社区移植版。'),
    button('项目主页', () => api.openLink('https://github.com/AaronXieA/PCL.Mac.Win')),
    button('检查更新', () => api.checkUpdates()));
}
refresh().then(render).catch(error => showMessage('启动失败', error.message));
