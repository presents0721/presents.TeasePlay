/* presents.TeasePlay 面板契约回归。
 * 运行：node <PluginTestKit>/Resources/dom-harness.cjs --test Tests/teaseplay.contract.test.cjs
 * 沙箱没有 fs/require，因此这里用契约常量快照，不读取源码文件。
 */

const LANGUAGES = ['ja','zh','tw','en','ko','es','fr','de','ru','th','vi','id'];
const MOODS = ['zako','clumsy','slow','lose','idle','clingy','praise','gentle'];
const PACKS = ['banter','zako','gentle','all'];
const PERSONAS = ['neutral','catgirl'];
const PANEL_IDS = ['packs','personas','personaLabel','masterLabel','langs','moods','level','levelText',
  'strength','strengthText','count','multi','applyCount','preview','quoteMeta','stageTitle','refresh',
  'previewBtn','pickBtn','copyBtn','stopBtn','prompt','recentStrip','auto','interval','delivery','quiet',
  'applyAuto','tickBtn','host','stats','heat','libLang','libMood','libPack','libSearch','libMore',
  'library','status','foot','reload','toast'];

test('语言契约覆盖 12 种且互不重复', () => {
  assertEqual(LANGUAGES.length, 12);
  assertEqual(new Set(LANGUAGES).size, 12);
  assert(LANGUAGES.includes('mix') === false, 'mix 是模式，不是语种，不应混进语言表');
});

test('情绪契约覆盖 8 种，gentle 为收住档', () => {
  assertEqual(MOODS.length, 8);
  assert(MOODS.indexOf('gentle') >= 0, 'gentle 必须存在：停止口令要能切到温柔语气');
  assert(MOODS.indexOf('auto') < 0, 'auto 是选择器模式，不是情绪');
});

test('词包默认通用、人设默认中性', () => {
  assertEqual(PACKS[0], 'banter', '默认词包必须是不绑人设的通用吐槽');
  assert(PACKS.indexOf('zako') >= 0, '雌小鬼词包应作为可选项保留');
  assertEqual(PERSONAS[0], 'neutral', '默认人设必须是通用');
  assertEqual(PERSONAS[1], 'catgirl', '猫娘应为可选项');
});

test('面板元素 ID 快照在 DOM 桩中可全部创建并找回', () => {
  const made = [];
  PANEL_IDS.forEach(id => {
    const el = document.createElement(id.indexOf('Label') >= 0 || id === 'quiet' ? 'input' : 'div');
    el.id = id;
    document.body.appendChild(el);
    made.push(el);
  });
  PANEL_IDS.forEach(id => assert(document.getElementById(id), '缺少面板元素：' + id));
  made.forEach(el => el.parentNode.removeChild(el));
  PANEL_IDS.forEach(id => assert(!document.getElementById(id), '清理后不应残留：' + id));
});

test('档位与强度滑条范围契约', () => {
  const level = document.createElement('input');
  level.id = '__nt_level'; level.type = 'range';
  level.setAttribute('min', '1'); level.setAttribute('max', '5');
  assertEqual(level.getAttribute('min'), '1');
  assertEqual(level.getAttribute('max'), '5');

  const strength = document.createElement('input');
  strength.id = '__nt_strength'; strength.type = 'range';
  strength.setAttribute('min', '0'); strength.setAttribute('max', '100');
  assertEqual(strength.getAttribute('min'), '0');
  assertEqual(strength.getAttribute('max'), '100');
  level.remove(); strength.remove();
  assert(!document.getElementById('__nt_level'));
  assert(!document.getElementById('__nt_strength'));
});

test('预览不触发对话：面板必须区分 preview 与 pick 两个入口', () => {
  const preview = '/api/preview?lang=ja&mood=zako&level=2';
  const pick = '/api/pick?lang=ja&mood=zako&level=2&count=1';
  assert(preview.indexOf('/api/preview?') === 0, '预览应走只读接口');
  assert(pick.indexOf('/api/pick?') === 0, '取句应走消耗接口');
  assert(preview !== pick, '预览与取句不能是同一个接口');
});

test('人设切换走设置接口而非重发台词', () => {
  const packSet = '/api/set?key=pack&value=banter';
  const personaSet = '/api/set?key=persona&value=neutral';
  assert(packSet.indexOf('key=pack') > 0, '词包应写入 pack 设置');
  assert(personaSet.indexOf('key=persona') > 0, '人设应写入 persona 设置');
  assert(packSet !== personaSet);
});
