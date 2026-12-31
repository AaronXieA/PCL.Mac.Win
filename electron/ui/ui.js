'use strict';
const api = window.launcher;
const nav = document.querySelector('#nav'), sidebar = document.querySelector('#sidebar');
const content = document.querySelector('#content'), status = document.querySelector('#status');
const dialog = document.querySelector('#dialog'), dialogBody = document.querySelector('#dialogBody');
let state, page = '启动', busy = false, versions = [], loaderVersions = [], projects = [], releases = [], javaVersions = [];
let target = '', provider = 'Modrinth', kind = 'mod', query = '';
let settingsTab = '启动器', moreTab = '关于与鸣谢', instanceTab = '配置';
let resourceRequest = 0, resourceLoading = false, resourceError = '';
const tabs = { '启动': 'iconLaunchPage', '下载': 'iconDownloadPage', '联机': 'iconMultiplayerPage', '设置': 'iconSettingsPage', '更多': 'iconMorePage' };
const resources = { 'Mod': ['mod', 'iconMod'], '资源包': ['resourcepack', 'iconPicture'], '光影包': ['shader', 'iconSun'], '整合包': ['modpack', 'iconBox'] };
function icon(name) { return el('span', null, 'icon ' + name); }
function image(name, cls = '') { const img = el('img', null, cls); img.src = 'assets/' + name; img.alt = ''; return img; }
function iconButton(label, name, action, cls) {
  const b = button(label, action, cls); b.prepend(icon(name)); return b;
}
let appearance = { homepage: '空白', mode: '智能', opacity: 100 }, background = null;
try { Object.assign(appearance, JSON.parse(localStorage.getItem('appearance') || '{}')); } catch {}
function saveAppearance() {
  localStorage.setItem('appearance', JSON.stringify(appearance));
  applyAppearance();
}
function applyAppearance() {
  const wall = document.querySelector('#wallpaper');
  wall.hidden = !background;
  document.body.classList.toggle('custom-background', !!background);
  if (!background) return;
  wall.style.setProperty('--wall-image', 'url("' + background + '")');
  wall.style.setProperty('--wall-opacity', String(Math.max(0, Math.min(100, Number(appearance.opacity))) / 100));
  const mode = { '智能': 'fit', '适应': 'fit', '平铺': 'tile', '居中': 'center' }[appearance.mode] || 'fit';
  wall.className = mode;
  if (appearance.mode === '智能') {
    const img = new Image();
    img.onload = () => {
      if (appearance.mode === '智能' && img.naturalWidth < innerWidth / 2 && img.naturalHeight < innerHeight / 2)
        wall.className = 'tile';
    };
    img.src = background;
  }
}
async function loadBackground() {
  if (!api.getBackground) return;
  background = await api.getBackground(); applyAppearance();
}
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
function navigate(next, detail) {
  if (busy) return;
  resourceRequest++; resourceLoading = false; resourceError = '';
  page = next;
  if (next === '资源' && detail) { kind = detail; projects = []; releases = []; query = ''; }
  if (next === '设置' && detail) settingsTab = detail;
  if (next === '更多' && detail) moreTab = detail;
  if (next === '实例设置' && detail) instanceTab = detail;
  render();
  if (next === '下载' && !versions.length) loadVersions();
  if (next === '资源') searchResources();
}
async function loadVersions() {
  try { versions = await run(() => request('versions')); if (page === '下载') render(); }
  catch (error) { showMessage('获取版本失败', error.message); }
}
function sideItem(label, name, active, action) {
  const b = iconButton(label, name, action, 'side-item' + (active ? ' active' : ''));
  if (active) b.setAttribute('aria-current', 'page');
  sidebar.append(b);
}
function renderSidebar() {
  sidebar.hidden = false;
  sidebar.className = '';
  if (page === '启动') { sidebar.className = 'launch'; return; }
  if (page === '下载' || page === '资源') {
    sidebar.append(el('div', 'Minecraft', 'group-label'));
    sideItem('游戏下载', 'iconBlock', page === '下载', () => navigate('下载'));
    sidebar.append(el('div', '社区资源', 'group-label'));
    for (const [label, [type, name]] of Object.entries(resources))
      sideItem(label, name, page === '资源' && kind === type, () => navigate('资源', type));
  } else if (page === '设置') {
    sidebar.className = 'settings';
    for (const [label, name] of [['启动器','iconSettingsPage'],['Java 管理','iconJava'],['其它','iconBox']])
      sideItem(label, name, settingsTab === label, () => navigate('设置', label));
  } else if (page === '更多') {
    sidebar.className = 'more';
    for (const [label, name] of [['关于与鸣谢','iconAbout'],['百宝箱','iconBox']])
      sideItem(label, name, moreTab === label, () => navigate('更多', label));
  } else if (page === '实例列表' || page === '实例设置') {
    sidebar.className = 'settings';
    if (page === '实例列表') sideItem('游戏实例', 'iconBlock', true, () => navigate('实例列表'));
    else for (const [label, name] of [['配置','iconSettingsPage'],['Mod 管理','iconMod'],['资源包','iconPicture'],['光影包','iconSun']])
      sideItem(label, name, instanceTab === label, () => navigate('实例设置', label));
  } else if (page === '联机') {
    sideItem('联机', 'iconMultiplayerPage', true, () => navigate('联机'));
  }
}
function render() {
  nav.replaceChildren(); sidebar.replaceChildren(); content.replaceChildren();
  const sub = document.querySelector('#subnav');
  const isSub = page === '实例列表' || page === '实例设置';
  document.querySelector('header').classList.toggle('subpage', isSub);
  nav.hidden = isSub; sub.hidden = !isSub; sub.replaceChildren();
  if (isSub) {
    const back = iconButton('', 'btnBack', () => navigate('启动'), 'back-button');
    back.setAttribute('aria-label', '返回启动页'); sub.append(back, el('span', page));
  }
  for (const [name, glyph] of Object.entries(tabs)) {
    const active = page === name || name === '下载' && page === '资源';
    const b = iconButton(name, glyph, () => navigate(name), active ? 'active' : '');
    if (active) b.setAttribute('aria-current', 'page');
    nav.append(b);
  }
  renderSidebar();
  if (page === '启动') return launchPage();
  if (page === '下载') downloadPage();
  if (page === '资源') resourcePage();
  if (page === '联机') multiplayerPage();
  if (page === '设置') settingsPage();
  if (page === '更多') morePage();
  if (page === '实例列表') instanceListPage();
  if (page === '实例设置') instanceSettingsPage();
}
function instanceSelect(parent) {
  return labelled(parent, '游戏实例', select(state.instances, target, x => x.name));
}
function launchPage() {
  const account = el('div', null, 'account');
  account.tabIndex = 0; account.setAttribute('role', 'button'); account.setAttribute('aria-label', '切换账号');
  account.onclick = accountDialog;
  account.onkeydown = e => { if (e.target === account && (e.key === 'Enter' || e.key === ' ')) { e.preventDefault(); accountDialog(); } };
  account.append(image('steve-head.svg', 'avatar'),
    el('span', state.settings.accountMode === '微软' ? state.settings.microsoftProfileName || '微软账号' :
      state.settings.accountMode === '第三方' ? state.yggName || '第三方账号' : state.settings.playerName),
    el('small', state.settings.accountMode + '账号'));
  const tools = el('div', null, 'account-tools');
  const skin = iconButton('', 'iconPicture', () => {});
  skin.title = '皮肤与披风'; skin.setAttribute('aria-label', skin.title);
  skin.onclick = e => { e.stopPropagation(); page = '设置'; settingsTab = '其它'; render(); skinPage(); };
  tools.append(skin); account.append(tools);
  const actions = el('div', null, 'launch-actions');
  const instance = state.instances.find(i => i.name === target) || state.instances[0];
  const launch = button(instance ? '启动游戏' : '下载游戏', async () => {
    if (!instance) return navigate('下载');
    if (state.settings.accountMode === '离线' && !await confirmDialog('正版购买提醒', '当前使用离线账号。请支持 Minecraft Java 正版购买。是否继续？')) return;
    await run(() => request('launch', { instance: instance.name }));
  }, instance ? 'primary' : '');
  launch.append(el('small', instance ? instance.name : '未找到可用的游戏实例'));
  actions.append(launch);
  const controls = row(actions, button('实例选择', () => navigate('实例列表')));
  if (instance) controls.append(button('实例设置', () => navigate('实例设置', '配置')));
  sidebar.append(account, actions);
  if (appearance.homepage === '[内置] 控件预览') demoHomepage();
}
function demoHomepage() {
  content.append(el('div', '这是一个用于预览与测试控件的主页！', 'tip'));
  const c = card('可折叠的卡片');
  c.classList.add('foldable');
  const title = c.querySelector('h2'), toggle = button('可折叠的卡片', () => {
    const open = c.classList.toggle('open'); toggle.setAttribute('aria-expanded', String(open));
  });
  toggle.setAttribute('aria-expanded', 'false'); title.replaceChildren(toggle);
  c.append(el('p', '文本'));
  row(c, button('普通按钮', () => {}), button('高亮按钮', () => {}, 'primary'));
  card('不可折叠的卡片').append(el('p', '该卡片默认展开'));
  const controls = card('其它控件');
  controls.append(select(['下拉选择框','entry0','entry1']), el('input'));
}
function instanceListPage() {
  const root = card('当前目录');
  root.append(el('p', '路径：' + state.settings.gameRoot), el('p', '实例数：' + state.instances.length));
  for (const [label, modded] of [['可安装 Mod', true], ['常规实例', false]]) {
    const list = state.instances.filter(i => (i.loader !== '原版' && i.loader !== 'Vanilla' && !!i.loader) === modded);
    if (!list.length) continue;
    const c = card(label);
    for (const i of list) {
      const b = button('', async () => {
        await run(() => request('saveSettings', { settings: { ...state.settings, selectedInstance: i.name } }));
        await refresh(); navigate('启动');
      }, 'list-item');
      b.append(image('iconGrassBlock.png'), el('span', i.name)); c.append(b);
    }
  }
  if (!state.instances.length) root.append(button('下载游戏', () => navigate('下载')));
}
function instanceSettingsPage() {
  if (!target) { card('实例设置').append(el('p', '未找到可用的游戏实例')); return; }
  if (instanceTab === '配置') {
    const c = card('实例信息'), i = state.instances.find(x => x.name === target);
    if (!i) return;
    c.append(el('p', '名称：' + i.name), el('p', '游戏版本：' + i.gameVersion), el('p', '加载器：' + i.loader), el('p', '路径：' + i.directory));
    c.append(button('下载资源', () => navigate('资源', 'mod')));
    return;
  }
  const folder = { 'Mod 管理': 'mods', '资源包': 'resourcepacks', '光影包': 'shaderpacks' }[instanceTab];
  const c = card(instanceTab);
  const load = async () => {
    const list = await run(() => request('modList', { instance: target }));
    c.querySelectorAll('.list-item').forEach(n => n.remove());
    for (const file of list.filter(f => f.path.split(/[\\/]/).at(-2) === folder)) {
      const b = button('', async () => {
        const rel = file.path.split(/[\\/]/).slice(-2).join('/');
        await run(() => request('modToggle', { instance: target, path: rel })); await load();
      }, 'list-item');
      b.append(icon(file.disabled ? 'btnDisable' : 'btnEnable'), el('span', file.name), el('small', file.disabled ? '点击恢复' : '点击停用')); c.append(b);
    }
  };
  const controls = row(c, button('刷新', load), button('下载资源', () => navigate('资源',
    { mods: 'mod', resourcepacks: 'resourcepack', shaderpacks: 'shader' }[folder])));
  if (folder === 'mods') controls.append(button('检查更新', async () => {
    const updates = await run(() => request('checkMods', { instance: target }));
    if (!updates.length) return showMessage('模组更新', '没有兼容更新。');
    if (await confirmDialog('模组更新', updates.map(u => u.oldFile + ' → ' + u.newVersion).join('\n')))
      await run(() => request('applyMods', { instance: target, updates }));
  }), button('撤回更新', async () => {
    if (await confirmDialog('撤回更新', '恢复最近一次模组备份？')) await run(() => request('undoMods', { instance: target }));
  }));
  load().catch(error => showMessage('加载失败', error.message));
}
function accountDialog() {
  dialogBody.replaceChildren(el('h2', '账号列表'));
  async function switchAccount(mode, name) {
    await run(() => request('saveSettings', { settings: { ...state.settings, accountMode: mode, playerName: name || state.settings.playerName } }));
    dialog.close(); await reload();
  }
  for (const [mode, name] of [['离线', state.settings.playerName],
    ...(state.hasMicrosoft ? [['微软', state.settings.microsoftProfileName || '微软账号']] : []),
    ...(state.yggName ? [['第三方', state.yggName]] : [])]) {
    const b = button('', () => switchAccount(mode), 'list-item');
    b.append(icon(mode === '离线' ? 'iconOfflineAccount' : mode === '微软' ? 'iconMicrosoftAccount' : 'iconThirdpartyAccount'),
      el('span', name), el('small', mode + '账号' + (state.settings.accountMode === mode ? ' · 当前' : '')));
    dialogBody.append(b);
  }
  row(dialogBody, button('管理账号', () => { dialog.close(); navigate('设置', '其它'); }), button('取消', () => dialog.close()));
  dialog.showModal();
}
function downloadPage() {
  if (!versions.length) {
    const c = card('最新版本');
    c.append(el('p', busy ? '加载中…' : '尚未获取版本列表'), button('刷新版本', loadVersions));
    return;
  }
  function versionRow(parent, v) {
    const b = button('', () => installOptions(v), 'list-item');
    b.append(image(v.type === 'release' ? 'iconRelease.png' : v.type === 'snapshot' ? 'iconBeta.png' : 'iconAlpha.png'),
      el('span', v.id));
    parent.append(b);
  }
  const latest = card('最新版本');
  for (const type of ['release','snapshot']) {
    const v = versions.find(x => x.type === type);
    if (v) versionRow(latest, v);
  }
  for (const [title, types] of [['正式版',['release']],['快照版',['snapshot']],['历史版本',['old_alpha','old_beta']]]) {
    const list = versions.filter(v => types.includes(v.type));
    if (!list.length) continue;
    const c = el('article', null, 'card foldable');
    const h = el('h2'); const toggle = button(title + '（' + list.length + '）', () => {
      const open = c.classList.toggle('open'); toggle.setAttribute('aria-expanded', String(open));
    });
    toggle.setAttribute('aria-expanded', 'false'); h.append(toggle); c.append(h);
    for (const v of list) versionRow(c, v);
    content.append(c);
  }
  const c = card('其它'); row(c, button('刷新版本', loadVersions), button('导入整合包', importPack));
}
async function importPack() {
  const file = await api.chooseFile('import'); if (!file) return;
  await run(() => request('import', { file, name: '导入的整合包' })); await reload();
}
function installOptions(version) {
  dialogBody.replaceChildren(el('h2', '安装 ' + version.id));
  const name = field(dialogBody, '实例名称', version.id);
  const loader = labelled(dialogBody, '加载器', select(['原版','Fabric','Forge','NeoForge'], '原版'));
  const lv = labelled(dialogBody, 'Forge / NeoForge 版本', select([]));
  loader.onchange = () => lv.replaceChildren();
  row(dialogBody, button('获取加载器版本', async () => {
    loaderVersions = await run(() => request('loaderVersions', { loader: loader.value, version: version.id }));
    const fresh = select(loaderVersions); lv.replaceChildren(...fresh.children);
  }));
  row(dialogBody, button('安装实例', async () => {
    await run(() => request('install', { version: version.id, name: name.value, loader: loader.value, loaderVersion: lv.value }));
    dialog.close(); await reload();
  }, 'primary'), button('取消', () => dialog.close()));
  dialog.showModal();
}
async function searchResources() {
  const id = ++resourceRequest;
  resourceLoading = true; resourceError = ''; projects = []; render();
  try {
    const result = await request('search', { provider, type: kind, query });
    if (id !== resourceRequest || page !== '资源') return;
    projects = result;
  } catch (error) {
    if (id !== resourceRequest || page !== '资源') return;
    resourceError = error.message;
  } finally {
    if (id === resourceRequest && page === '资源') { resourceLoading = false; render(); }
  }
}
function resourcePage() {
  const search = el('form', null, 'search-box');
  const input = el('input'); input.type = 'search'; input.placeholder = '搜索' + (Object.keys(resources).find(k => resources[k][0] === kind) || '资源'); input.value = query;
  input.oninput = () => { query = input.value; };
  const submit = el('button', null, 'search-submit'); submit.type = 'submit'; submit.setAttribute('aria-label', '搜索'); submit.append(icon('iconSearch'));
  search.append(input, submit);
  search.onsubmit = e => {
    e.preventDefault(); if (busy) return;
    query = input.value; searchResources();
  };
  content.append(search);
  const filters = card('筛选器');
  const source = labelled(filters, '来源', select(state.curseAvailable ? ['Modrinth','CurseForge'] : ['Modrinth'], provider));
  source.onchange = () => { provider = source.value; searchResources(); };
  const instance = instanceSelect(filters);
  instance.onchange = () => { target = instance.value; projects = []; };
  if (resourceLoading) content.append(el('div', '加载中…', 'tip'));
  if (resourceError) {
    const error = card('搜索失败');
    error.append(el('p', resourceError), button('重试', searchResources));
  }
  if (projects.length) {
    const results = card('搜索结果');
    for (const project of projects) {
      const item = button('', async () => {
        target = instance.value;
        if (!target) throw new Error('请先安装游戏实例');
        releases = await run(() => request('modVersions', { project: project.id }));
        const inst = state.instances.find(i => i.name === target);
        const loader = inst?.loader?.startsWith('Fabric') ? 'fabric' : inst?.loader?.startsWith('NeoForge') ? 'neoforge' :
          inst?.loader?.startsWith('Forge') ? 'forge' : '';
        const compatible = releases.filter(v => v.gameVersions.includes(inst?.gameVersion) && (kind !== 'mod' || v.loaders.includes(loader)));
        dialogBody.replaceChildren(el('h2', project.title), el('p', project.description));
        if (!compatible.length) { dialogBody.append(el('p', '没有适用于当前实例的版本。'), button('关闭', () => dialog.close())); dialog.showModal(); return; }
        const choice = labelled(dialogBody, '兼容版本', select(compatible, null, v => v.name));
        row(dialogBody, button('安装资源', async () => {
          const v = compatible.find(x => x.id === choice.value);
          const file = v?.files?.find(f => /\.(jar|zip)$/i.test(f.name));
          if (!file) throw new Error('请选择可安装版本');
          if (kind === 'modpack') throw new Error('请先下载整合包，再从下载页面导入');
          await run(() => request('modInstall', { instance: target, type: kind, file })); dialog.close();
        }, 'primary'), button('取消', () => dialog.close()));
        dialog.showModal();
      }, 'list-item');
      const text = el('span', project.title); text.append(el('small', project.description));
      item.append(icon(resources[Object.keys(resources).find(k => resources[k][0] === kind)]?.[1] || 'iconMod'), text);
      results.append(item);
    }
  }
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
  const s = state.settings;
  if (settingsTab === '启动器') {
    const personal = card('个性化');
    const homepage = labelled(personal, '主页', select(['空白','[内置] 控件预览'], appearance.homepage));
    homepage.onchange = () => { appearance.homepage = homepage.value; saveAppearance(); };
    const bg = el('div', null, 'config-line');
    bg.append(el('span', '背景图片'), el('small', background ? '已设置' : '未设置'),
      button('选择图片', async () => {
        if (await api.chooseBackground()) { await loadBackground(); render(); }
      }));
    if (background) bg.append(button('清除', async () => { await api.clearBackground(); background = null; applyAppearance(); render(); }));
    personal.append(bg);
    const mode = labelled(personal, '显示方式', select(['智能','适应','平铺','居中'], appearance.mode));
    mode.onchange = () => { appearance.mode = mode.value; saveAppearance(); };
    if (background) {
      const opacity = labelled(personal, '不透明度', el('input'));
      opacity.type = 'range'; opacity.min = '0'; opacity.max = '100'; opacity.value = appearance.opacity;
      opacity.oninput = () => { appearance.opacity = Number(opacity.value); saveAppearance(); };
    }
    const c = card('游戏设置');
    const root = field(c, '游戏根目录', s.gameRoot);
    const memory = field(c, '内存 MB', s.memoryMb, 'number');
    row(c, button('保存设置', async () => {
      await run(() => request('saveSettings', { settings: { ...s, gameRoot: root.value, memoryMb: Number(memory.value) } })); await reload();
    }, 'primary'));
    return;
  }
  if (settingsTab === 'Java 管理') {
    const c = card('Java 设置'), java = field(c, 'Java 可执行文件', s.javaPath);
    row(c, button('选择 Java', async () => { const f = await api.chooseFile('java'); if (f) java.value = f; }),
      button('查找 Java', async () => { const list = await run(() => request('javaFind')); if (list.length) java.value = list[0]; else showMessage('Java', '未找到 Java'); }),
      button('保存设置', async () => {
        await run(() => request('saveSettings', { settings: { ...s, javaPath: java.value } })); await reload();
      }, 'primary'));
    const j = card('自动安装 Java'), list = labelled(j, 'Mojang Java', select(javaVersions, null, v => v.display));
    row(j, button('获取版本', async () => {
      javaVersions = await run(() => request('javaList')); const fresh = select(javaVersions, null, v => v.display); list.replaceChildren(...fresh.children);
    }), button('安装并选择', async () => {
      java.value = await run(() => request('javaInstall', { component: list.value }));
      await run(() => request('saveSettings', { settings: { ...s, javaPath: java.value } })); await reload();
    }, 'primary'));
    return;
  }
  const c = card('离线账号');
  const name = field(c, '玩家名称', s.playerName);
  row(c, button('使用离线账号', async () => {
    await run(() => request('saveSettings', { settings: { ...s, playerName: name.value, accountMode: '离线' } })); await reload();
  }, 'primary'));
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
  if (moreTab === '百宝箱') {
    const c = card('百宝箱');
    const today = new Date().toLocaleDateString('sv-SE');
    let seed = 0;
    for (const ch of state.settings.playerName + today) seed = (seed * 257 + ch.charCodeAt(0)) >>> 0;
    row(c, button('今日人品', () => showMessage('今日人品 - ' + today, '你今天的人品值是：' + (seed % 100 + 1))));
    return;
  }
  const about = card('关于');
  function profile(parent, avatar, name, description, url) {
    const r = el('div', null, 'profile-row');
    r.append(image(avatar), el('span', name), el('small', description));
    if (url) r.append(button('GitHub', () => api.openLink(url)));
    parent.append(r);
  }
  profile(about, 'LTCatt.png', '龙腾猫跃', 'Plain Craft Launcher 的作者', 'https://github.com/LTCatt');
  profile(about, 'AaronXieA.png', 'AaronXieA', 'PCL.Mac XE 作者', 'https://github.com/AaronXieA');
  profile(about, 'PCLMac.png', 'PCL.Mac.Win', 'PCL.Mac XE Windows 社区移植版', 'https://github.com/AaronXieA/PCL.Mac.Win');
  row(about, button('检查更新', () => api.checkUpdates()));
  const thanks = card('特别鸣谢');
  profile(thanks, 'PCLCommunity.png', 'PCL Community', 'Plain Craft Launcher 非官方社区', 'https://github.com/PCL-Community');
  profile(thanks, 'bangbang93.png', 'bangbang93', 'BMCLAPI 镜像源', 'https://github.com/bangbang93');
  card('许可与版权声明').append(el('p', 'PCL.Mac XE · CylorineStudio · MIT License'), el('p', 'Plain Craft Launcher · 成都瓜皮龙科技有限公司'));
}
Promise.all([refresh(), loadBackground()]).then(render).catch(error => showMessage('启动失败', error.message));
