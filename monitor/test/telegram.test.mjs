import test from 'node:test';
import assert from 'node:assert/strict';
import { processUpdates, statusText, alertText } from '../lib/telegram.mjs';

const msg = (id, text, chatId = 42) => ({
  update_id: id,
  message: { chat: { id: chatId }, from: { first_name: 'Ramzi' }, text },
});

test('/start cadastra o chat e responde com confirmação', () => {
  const r = processUpdates([msg(10, '/start 51 99999-0000')], { offset: 0, subscribers: [] }, 'status');

  assert.equal(r.offset, 11);
  assert.equal(r.subscribers.length, 1);
  assert.equal(r.subscribers[0].chatId, 42);
  assert.match(r.subscribers[0].phone, /^\(51\) \u2022{5}-0000$/);
  assert.match(r.replies[0].text, /Cadastro confirmado/);
});

test('/start aceita o formato /start@bot (grupos)', () => {
  const r = processUpdates([msg(1, '/start@alerta_sefaz_bot')], { offset: 0, subscribers: [] }, 'status');
  assert.equal(r.subscribers.length, 1);
});

test('/status responde a situação atual sem alterar cadastro', () => {
  const r = processUpdates(
    [msg(2, '/status')],
    { offset: 0, subscribers: [{ chatId: 42, name: 'Ramzi' }] },
    '🟢 tudo ok',
  );
  assert.equal(r.replies[0].text, '🟢 tudo ok');
  assert.equal(r.subscribers.length, 1);
});

test('/parar remove o chat da lista', () => {
  const r = processUpdates(
    [msg(3, '/parar')],
    { offset: 0, subscribers: [{ chatId: 42 }, { chatId: 99 }] },
    'status',
  );
  assert.deepEqual(
    r.subscribers.map((s) => s.chatId),
    [99],
  );
  assert.match(r.replies[0].text, /cancelados/i);
});

test('ignora mensagens que não são comandos e avança o offset', () => {
  const r = processUpdates(
    [msg(7, 'oi'), msg(8, '/start')],
    { offset: 0, subscribers: [] },
    'status',
  );
  assert.equal(r.offset, 9);
  assert.equal(r.subscribers.length, 1);
});

test('textos de status e alerta preservam título e mensagem', () => {
  assert.equal(statusText({ title: 'T', message: 'M' }), 'T\n\nM');
  assert.equal(alertText({ title: 'A', message: 'B' }), 'A\n\nB');
});
