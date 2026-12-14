'use strict';
const byId = id => document.getElementById(id);
const scenarioButtons = Array.from(document.querySelectorAll('[data-scenario]'));
const filterButtons = Array.from(document.querySelectorAll('[data-filter]'));
const reasons = {
  checks_passed:'Проверки пройдены', liquidity_removed:'Плотность исчезла',
  stale_snapshot:'Снимок устарел', future_snapshot:'Снимок из будущего',
  liquidity_unknown:'Нет данных о плотности', snapshot_not_found:'Снимок не найден',
  invalid_proposal:'Некорректная заявка', symbol_mismatch:'Инструмент не совпадает',
  invalid_stop:'Стоп не с той стороны', notional_limit:'Превышен лимит номинала',
  risk_limit:'Превышен денежный лимит риска', risk_per_trade_limit:'Превышен процент риска на сделку', policy_unavailable:'Настройки рисков недоступны', approval_required:'Подтверди вход в WPF', stale_signal:'Сигнал устарел', precision_underflow:'Слишком малое значение'
};
const num = new Intl.NumberFormat('ru-RU', {maximumFractionDigits: 12});
const fmt = new Intl.DateTimeFormat('ru-RU', {dateStyle:'short',timeStyle:'medium'});
const tm = new Intl.DateTimeFormat('ru-RU', {hour:'2-digit',minute:'2-digit',second:'2-digit'});
let state = null, filter = 'all', online = false, running = false, requestSerial = 0, paintKey = '';
const label = outcome => outcome === 'pass' ? 'Пропущено' : 'Заблокировано';
const reason = decision => reasons[decision.reason] || decision.reason || '—';
const add = (parent, tag, value, cls) => {
  const el = document.createElement(tag);
  if (cls) el.className = cls;
  if (value !== null && value !== undefined) el.textContent = value;
  parent.append(el);
  return el;
};
const time = (x, formatter = fmt) => x ? formatter.format(new Date(x)) : '—';
const number = x => Number.isFinite(x) ? num.format(x) : '—';
function availability(value, text, writable) {
  online = value && writable;
  const el = byId('status');
  el.dataset.state = online ? 'online' : 'offline';
  el.replaceChildren(document.createElement('i'), document.createTextNode(text));
  scenarioButtons.forEach(b => { b.disabled = !online || running; });
}
function feedback(text, kind) {
  const el = byId('run-result');
  el.textContent = text;
  el.dataset.state = kind;
}
function showDetails(row) {
  const list = byId('detail-fields'), p = row.proposal, d = row.decision, receipt = row.exchangeReceipt;
  list.replaceChildren();
  [
    ['Заявка', p.requestId], ['Результат', label(d.outcome)], ['Причина', reason(d)],
    ['Инструмент', p.symbol || '—'], ['Снимок', p.snapshotId || '—'], ['Сторона', p.side || '—'],
    ['Количество', number(p.quantity)], ['Вход', number(p.entry)], ['Стоп', number(p.stop)],
    ['Номинал', number(d.notional)], ['Риск до стопа (модель)', number(d.stopDistanceRisk)],
    ...(d.maxRiskPerTradePercent == null ? [] : [
      ['Риск от капитала, %', number(d.riskPercentOfEquity)],
      ['Лимит риска, %', number(d.maxRiskPerTradePercent)], ['Денежный эквивалент лимита', number(d.perTradeBudget)]
    ]),
    ['Снимок на', time(d.snapshotTimeUtc)], ['Время симуляции', time(d.replayTimeUtc)],
    ['Записано в журнал', time(row.loggedAtUtc)], ['Правила', d.policyVersion],
    ['Квитанция симулятора', receipt ? receipt.submissionId : 'Нет отправки']
  ].forEach(([title,value]) => { add(list,'dt',title); add(list,'dd',value); });
  byId('details').showModal();
}
function render() {
  if (!state) return;
  const rows = state.recent.filter(x => filter === 'all' || x.decision.outcome === filter);
  const key = filter + ':' + rows.map(x => x.proposal.requestId).join('|');
  if (key === paintKey) return;
  paintKey = key;
  const body = byId('rows'), empty = byId('empty');
  body.replaceChildren();
  for (const row of rows) {
    const p = row.proposal, d = row.decision;
    const tr = add(body,'tr');
    const when = add(add(tr,'td'),'time',time(row.loggedAtUtc,tm));
    when.dateTime = row.loggedAtUtc;
    when.title = time(row.loggedAtUtc);
    const instrument = add(tr,'td',p.symbol || '—');
    add(instrument,'small',p.snapshotId || '—');
    const result = add(tr,'td');
    add(result,'span',label(d.outcome),'pill ' + d.outcome);
    add(result,'small',reason(d));
    const button = add(add(tr,'td'),'button','Детали','outline');
    button.type = 'button';
    button.setAttribute('aria-label','Детали заявки ' + p.requestId);
    button.addEventListener('click',()=>showDetails(row));
  }
  empty.hidden = rows.length > 0;
  empty.textContent = filter === 'all' ? 'В журнале пока нет решений.' : 'Среди последних решений нет строк для этого фильтра.';
  byId('count').textContent = 'Показано ' + rows.length + ' из ' + state.recent.length + ' последних';
}
async function refresh() {
  const serial = ++requestSerial;
  try {
    const response = await fetch('/v1/dashboard',{cache:'no-store', signal:AbortSignal.timeout(4500)});
    if (!response.ok) throw new Error('HTTP ' + response.status);
    const data = await response.json();
    if (serial !== requestSerial) return;
    state = data;
    availability(true,!data.journalAvailable ? 'Журнал недоступен' : !data.policyAvailable ? 'Правила недоступны' : 'Коннектор онлайн',data.journalAvailable && data.policyAvailable);
    for (const [id,value] of [['total',data.total],['passed',data.passed],['rejected',data.rejected]]) byId(id).textContent = number(value);
    byId('policy').textContent = 'Правила: ' + data.policyVersion;
    byId('updated').textContent = 'Обновлено в ' + tm.format(new Date());
    render();
  } catch {
    if (serial !== requestSerial) return;
    availability(false,'Нет связи с коннектором',false);
    if (!state) byId('empty').textContent = 'Журнал недоступен. Проверь, запущен ли Dexter RiskGate.';
    byId('updated').textContent = state ? 'Сохранённые на экране данные' : 'Данных нет';
  }
}
async function run(button) {
  if (!online || running) return;
  running = true;
  scenarioButtons.forEach(b => { b.disabled = true; });
  feedback('Проверяю заявку…','');
  try {
    const p = {requestId:'dash-' + crypto.randomUUID(),snapshotId:button.dataset.scenario,symbol:'BTCUSDT',side:'long',quantity:0.005,entry:60000,stop:59800,signalAtUtc:new Date().toISOString()};
    const response = await fetch('/v1/orders',{
      method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(p),signal:AbortSignal.timeout(6000)
    });
    if (!response.ok) throw new Error('HTTP ' + response.status);
    const result = await response.json();
    const d = result.decision;
    feedback(label(d.outcome) + ': ' + reason(d) + '.',d.outcome);
  } catch {
    feedback('Ответ не получен. Обнови журнал, прежде чем запускать сценарий снова.','error');
  } finally {
    await refresh();
    running = false;
    scenarioButtons.forEach(b => { b.disabled = !online; });
  }
}
scenarioButtons.forEach(b => {
  b.disabled = true;
  b.addEventListener('click',()=>run(b));
});
filterButtons.forEach(b => b.addEventListener('click',()=>{
  filter = b.dataset.filter;
  filterButtons.forEach(x => x.setAttribute('aria-pressed',String(x === b)));
  render();
}));
byId('reload').addEventListener('click',refresh);
refresh();
setInterval(()=>{ if (!document.hidden) refresh(); },5000);

