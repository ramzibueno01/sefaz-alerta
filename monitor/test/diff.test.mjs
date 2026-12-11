import test from 'node:test';
import assert from 'node:assert/strict';
import { diffStates, buildNotification, buildSnapshot } from '../lib/diff.mjs';

const cfg = {
  services: ['autorizacao', 'statusServico'],
  kinds: ['queda', 'recuperado', 'instabilidade', 'estabilizado'],
  cooldownMinutes: 10,
  ufs: [],
};

const status = (autorizacao, statusServico = 'ok') => ({
  updatedAt: '2026-12-11T17:00:00-03:00',
  providers: { SP: { autorizacao, statusServico } },
});

test('primeiro contato apenas registra o estado, sem alertar', () => {
  const { events, tracking } = diffStates({}, status('down'), cfg);
  assert.equal(events.length, 0);
  assert.equal(tracking['SP::autorizacao'].state, 'down');
});

test('detecta queda e recuperação com duração', () => {
  const t0 = Date.parse('2026-12-11T17:00:00-03:00');
  const first = diffStates({}, status('ok'), cfg, t0);

  const down = diffStates(
    { providers: first.tracking && status('ok').providers, tracking: first.tracking },
    { ...status('down'), updatedAt: '2026-12-11T17:20:00-03:00' },
    cfg,
    t0 + 20 * 60_000,
  );
  assert.equal(down.events.length, 1);
  assert.equal(down.events[0].kind, 'queda');
  assert.equal(down.events[0].uf, 'SP');

  const up = diffStates(
    { providers: status('down').providers, tracking: down.tracking },
    { ...status('ok'), updatedAt: '2026-12-11T18:05:00-03:00' },
    cfg,
    t0 + 65 * 60_000,
  );
  assert.equal(up.events.length, 1);
  assert.equal(up.events[0].kind, 'recuperado');
  assert.equal(up.events[0].durationMs, 45 * 60_000);
});

test('respeita o cooldown de quedas repetidas', () => {
  const t0 = Date.parse('2026-12-11T17:00:00-03:00');
  const first = diffStates({}, status('ok'), cfg, t0);

  const down = diffStates(
    { providers: status('ok').providers, tracking: first.tracking },
    status('down'),
    cfg,
    t0,
  );
  assert.equal(down.events.length, 1);

  const stillDown = diffStates(
    { providers: status('ok').providers, tracking: down.tracking },
    status('down'),
    cfg,
    t0 + 60_000,
  );
  assert.equal(stillDown.events.length, 0);
});

test('filtra por UF quando configurado', () => {
  const next = {
    updatedAt: '2026-12-11T17:00:00-03:00',
    providers: {
      SP: { autorizacao: 'ok', statusServico: 'ok' },
      BA: { autorizacao: 'down', statusServico: 'down' },
    },
  };
  const cfgBA = { ...cfg, ufs: ['BA'] };
  const { events } = diffStates(
    {
      providers: {
        SP: { autorizacao: 'ok', statusServico: 'ok' },
        BA: { autorizacao: 'ok', statusServico: 'ok' },
      },
      tracking: {},
    },
    next,
    cfgBA,
  );
  assert.deepEqual(
    events.map((e) => e.uf),
    ['BA', 'BA'],
  );
});

test('ok <-> warn não notifica, para não avisar a cada verificação', () => {
  const t0 = Date.parse('2026-12-11T17:00:00-03:00');
  const first = diffStates({}, status('ok'), cfg, t0);

  const warn = diffStates(
    { providers: status('ok').providers, tracking: first.tracking },
    status('ok', 'warn'),
    cfg,
    t0 + 5 * 60_000,
  );
  assert.equal(warn.events.length, 0);

  const back = diffStates(
    { providers: status('ok', 'warn').providers, tracking: warn.tracking },
    status('ok'),
    cfg,
    t0 + 10 * 60_000,
  );
  assert.equal(back.events.length, 0);
});

test('avisa quando a autorização entra e quando sai da contingência', () => {
  const t0 = Date.parse('2026-12-11T17:00:00-03:00');
  const first = diffStates({}, status('ok'), cfg, t0);

  const down = diffStates(
    { providers: status('ok').providers, tracking: first.tracking },
    { ...status('down'), updatedAt: '2026-12-11T17:10:00-03:00' },
    cfg,
    t0 + 10 * 60_000,
  );
  const entrada = buildNotification(down.events);
  assert.match(entrada.title, /em contingência/);
  assert.match(entrada.message, /em contingência/);

  const up = diffStates(
    { providers: status('down').providers, tracking: down.tracking },
    { ...status('ok'), updatedAt: '2026-12-11T17:30:00-03:00' },
    cfg,
    t0 + 30 * 60_000,
  );
  const saida = buildNotification(up.events);
  assert.match(saida.title, /saiu da contingência/);
  assert.match(saida.message, /saiu da contingência/);
});

test('monta notificação agrupada e snapshot legível', () => {
  const notification = buildNotification([
    { kind: 'queda', uf: 'BA', service: 'autorizacao', from: 'ok', to: 'down' },
    { kind: 'recuperado', uf: 'SP', service: 'statusServico', from: 'down', to: 'ok', durationMs: 90 * 60_000 },
  ]);
  assert.match(notification.title, /em contingência/);
  assert.match(notification.message, /BA · Autorização: FORA DO AR/);
  assert.match(notification.message, /em contingência/);
  assert.match(notification.message, /SP · Status Serviço: normalizado \(ficou 1h30 fora\)/);

  const snap = buildSnapshot(
    {
      updatedAt: '2026-12-11T17:00:00-03:00',
      providers: { BA: { autorizacao: 'down', statusServico: 'ok' } },
    },
    cfg,
  );
  assert.match(snap.title, /^Status SEFAZ/);
  assert.match(snap.message, /🔴 BA · Autorização/);
});
