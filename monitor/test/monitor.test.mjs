import test from 'node:test';
import assert from 'node:assert/strict';
import { parseDisponibilidade, SERVICE_LABELS } from '../lib/sefaz.mjs';
import { diffStates, buildNotification, buildSnapshot } from '../lib/diff.mjs';
import { processUpdates } from '../lib/telegram.mjs';

const BOLA = (cor) => `<td><img src="imagens/bola_${cor}_P.png" /></td>`;
const VAZIO = '<td><span></span></td>';

function linha(uf, bolas) {
  return `<tr class="linhaImparCentralizada"><td>${uf}</td>${bolas.join('')}<td>-</td>${VAZIO}${BOLA('verde')}</tr>`;
}

const HTML = `
<table class="tabelaListagemDados" cellspacing="0" rules="all" border="1"
  id="ctl00_ContentPlaceHolder1_gdvDisponibilidade2" style="border-collapse:collapse;">
  <caption>Visão Geral de Disponibilidade dos Serviços<br/><span class='fonte10'> - Última Verificação: 11/12/2026 17:20:00<br/><br/> - WebServices Versão 4.00</span></caption>
  <tr>
    <th scope="col">Autorizador</th><th scope="col">Autorização4</th>
    <th scope="col">Retorno Autorização4</th><th scope="col">Inutilização4</th>
    <th scope="col">Consulta Protocolo4</th><th scope="col">Status Serviço4</th>
    <th scope="col">Tempo Médio</th><th scope="col">Consulta Cadastro4</th>
    <th scope="col">Recepção Evento4</th>
  </tr>
  ${linha('AM', [BOLA('verde'), BOLA('verde'), BOLA('verde'), BOLA('verde'), BOLA('verde')])}
  ${linha('BA', [BOLA('vermelho'), BOLA('vermelho'), BOLA('vermelho'), BOLA('vermelho'), BOLA('vermelho')])}
  ${linha('SP', [BOLA('verde'), BOLA('verde'), BOLA('verde'), BOLA('verde'), BOLA('amarela')])}
</table>
`;

const CFG = {
  services: ['autorizacao', 'retornoAutorizacao', 'inutilizacao', 'consultaProtocolo', 'statusServico'],
  kinds: ['queda', 'recuperado'],
  cooldownMinutes: 0,
  ufs: [],
};

test('extrai horário de Brasília e UFs da tabela', () => {
  const s = parseDisponibilidade(HTML);
  assert.equal(s.updatedAt, '2026-12-11T17:20:00-03:00');
  assert.deepEqual(Object.keys(s.providers), ['AM', 'BA', 'SP']);
});

test('traduz as bolinhas para ok/warn/down', () => {
  const s = parseDisponibilidade(HTML);
  assert.equal(s.providers.AM.statusServico, 'ok');
  assert.equal(s.providers.BA.autorizacao, 'down');
  assert.equal(s.providers.SP.statusServico, 'warn');
});

test('“<span></span>” vira na e tempo médio “-” vira null', () => {
  const s = parseDisponibilidade(HTML);
  assert.equal(s.providers.AM.consultaCadastro, 'na');
  assert.equal(s.providers.AM.tempoMedio, null);
});

test('primeira execução apenas semeia o estado, sem alertar', () => {
  const s = parseDisponibilidade(HTML);
  const { events, tracking } = diffStates(
    { providers: {}, tracking: {} },
    s,
    CFG,
  );
  assert.equal(events.length, 0);
  assert.equal(tracking['BA::autorizacao'].state, 'down');
  assert.ok(tracking['BA::autorizacao'].since);
});

test('detecta queda quando o serviço passa de ok para down', () => {
  const antes = parseDisponibilidade(HTML);
  const estado = { providers: antes.providers, tracking: {} };
  const { tracking } = diffStates({ providers: {}, tracking: {} }, antes, CFG);

  const depois = JSON.parse(JSON.stringify(antes));
  depois.providers.AM.statusServico = 'down';
  depois.updatedAt = '2026-12-11T17:25:00-03:00';

  const now = Date.parse('2026-12-11T17:25:05-03:00');
  const { events, tracking: novo } = diffStates(
    { providers: antes.providers, tracking },
    depois,
    CFG,
    now,
  );

  const queda = events.find((e) => e.uf === 'AM' && e.service === 'statusServico');
  assert.ok(queda, 'deveria registrar a queda');
  assert.equal(queda.kind, 'queda');
  assert.equal(queda.from, 'ok');
  assert.equal(queda.to, 'down');
  assert.equal(novo['AM::statusServico'].state, 'down');

  const n = buildNotification([queda]);
  assert.match(n.title, /fora do ar/i);
  assert.equal(n.priority, 5);
});

test('detecta normalização e calcula a duração', () => {
  const antes = parseDisponibilidade(HTML);
  const { tracking } = diffStates({ providers: {}, tracking: {} }, antes, CFG);

  const depois = JSON.parse(JSON.stringify(antes));
  depois.providers.BA.autorizacao = 'ok';
  depois.updatedAt = '2026-12-11T17:32:00-03:00';

  const now = Date.parse('2026-12-11T17:32:05-03:00');
  const { events } = diffStates({ providers: antes.providers, tracking }, depois, CFG, now);

  const up = events.find((e) => e.uf === 'BA' && e.service === 'autorizacao');
  assert.ok(up, 'deveria registrar a normalização');
  assert.equal(up.kind, 'recuperado');
  assert.equal(up.durationMs, 12 * 60 * 1000);

  const n = buildNotification([up]);
  assert.match(n.title, /saiu da contingência/i);
  assert.match(n.message, /12 min/);
});

test('respeita o filtro de UFs', () => {
  const s = parseDisponibilidade(HTML);
  const { tracking } = diffStates({ providers: {}, tracking: {} }, s, { ...CFG, ufs: ['SP'] });
  assert.ok(tracking['SP::statusServico']);
  assert.equal(tracking['AM::statusServico'], undefined);
});

test('snapshot lista apenas o que não está verde', () => {
  const s = parseDisponibilidade(HTML);
  const snap = buildSnapshot(s, CFG);
  assert.match(snap.message, /BA/);
  assert.match(snap.message, /SP/);
  assert.doesNotMatch(snap.message, /AM/);
  assert.deepEqual(snap.tags, ['snapshot']);
  assert.equal(snap.priority, 1);
});

test('todos os serviços têm rótulo em português', () => {
  for (const svc of CFG.services) assert.ok(SERVICE_LABELS[svc], `rótulo ausente: ${svc}`);
});

// ---------------------------------------------------------------- Telegram

const update = (id, chatId, text, name = 'Ana') => ({
  update_id: id,
  message: { chat: { id: chatId }, from: { first_name: name }, text },
});

test('telegram: /start com telefone cadastra o chat', () => {
  const res = processUpdates(
    [update(5, 42, '/start 55 (11) 99999-0000')],
    { offset: 0, subscribers: [] },
    'status atual',
  );
  assert.equal(res.offset, 6);
  assert.equal(res.subscribers.length, 1);
  assert.equal(res.subscribers[0].chatId, 42);
  assert.match(res.subscribers[0].phone, /^\+55 \(11\) \u2022{5}-0000$/);
  assert.match(res.replies[0].text, /Cadastro confirmado/);
});

test('telegram: /start repetido não duplica o cadastro', () => {
  const primeira = processUpdates([update(1, 42, '/start 5511999990000')], { offset: 0, subscribers: [] }, '');
  const segunda = processUpdates([update(2, 42, '/start 5511999990000')], primeira, '');
  assert.equal(segunda.subscribers.length, 1);
});

test('telegram: /parar remove o chat', () => {
  const start = processUpdates([update(1, 42, '/start 5511999990000')], { offset: 0, subscribers: [] }, '');
  const parar = processUpdates([update(2, 42, '/parar')], start, '');
  assert.equal(parar.subscribers.length, 0);
  assert.match(parar.replies[0].text, /cancelados/i);
});

test('telegram: /status devolve o resumo atual', () => {
  const res = processUpdates([update(1, 42, '/status')], { offset: 0, subscribers: [] }, 'Tudo ok');
  assert.equal(res.replies[0].text, 'Tudo ok');
});

test('telegram: mensagem sem comando é ignorada', () => {
  const res = processUpdates([update(1, 42, 'oi')], { offset: 0, subscribers: [] }, '');
  assert.equal(res.replies.length, 0);
  assert.equal(res.subscribers.length, 0);
});
