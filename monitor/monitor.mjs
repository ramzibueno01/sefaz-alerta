#!/usr/bin/env node
/**
 * Monitor da SEFAZ (NF-e).
 *
 * 1. Lê a página pública "Consultar Disponibilidade" do Portal Nacional da NF-e.
 * 2. Compara com o estado salvo e detecta quedas / normalizações.
 * 3. Publica no ntfy (push do app) e no Telegram (quem se cadastrou).
 *
 * Uso:
 *   node monitor/monitor.mjs                 # execução normal (usada pelo GitHub Actions)
 *   node monitor/monitor.mjs --dry-run       # não envia nada, só mostra
 *   node monitor/monitor.mjs --force-snapshot # publica o resumo do status agora
 */
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { fetchSefazStatus } from './lib/sefaz.mjs';
import { diffStates, buildNotification, buildSnapshot } from './lib/diff.mjs';
import { publish } from './lib/notify.mjs';
import * as tg from './lib/telegram.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const args = new Set(process.argv.slice(2));
const env = (name, fallback = '') => {
  const value = process.env[name];
  return (value && value.trim()) || fallback;
};
const flag = (name) => /^(1|true|yes|on)$/i.test(env(name));
const DRY_RUN = args.has('--dry-run') || flag('DRY_RUN');
const FORCE_SNAPSHOT = args.has('--force-snapshot') || flag('FORCE_SNAPSHOT');

const cfg = JSON.parse(fs.readFileSync(path.join(HERE, 'config.json'), 'utf8'));
const STATE_PATH = path.resolve(HERE, env('STATE_FILE', 'state/status.json'));

const ntfy = {
  server: env('NTFY_SERVER', 'https://ntfy.sh'),
  topic: env('NTFY_TOPIC'),
  token: env('NTFY_TOKEN'),
  dryRun: DRY_RUN,
};

const telegram = {
  token: env('TELEGRAM_BOT_TOKEN'),
};

const ufFilter = env('UF_FILTER')
  ? env('UF_FILTER')
      .split(',')
      .map((s) => s.trim().toUpperCase())
      .filter(Boolean)
  : cfg.ufs ?? [];

const runtime = { ...cfg, ufs: ufFilter };

function loadState() {
  try {
    return JSON.parse(fs.readFileSync(STATE_PATH, 'utf8'));
  } catch {
    return { version: 1, providers: {}, tracking: {}, telegram: { offset: 0, subscribers: [] } };
  }
}

function saveState(state) {
  if (DRY_RUN) {
    console.log('[dry-run] estado não foi gravado em', STATE_PATH);
    return false;
  }
  fs.mkdirSync(path.dirname(STATE_PATH), { recursive: true });
  const before = (() => {
    try {
      return fs.readFileSync(STATE_PATH, 'utf8');
    } catch {
      return null;
    }
  })();
  const after = JSON.stringify(state, null, 2) + '\n';
  if (before === after) return false;
  fs.writeFileSync(STATE_PATH, after, 'utf8');
  return true;
}

function assertConfig() {
  if (!DRY_RUN && !ntfy.topic && !telegram.token) {
    throw new Error(
      'Nenhum canal configurado. Defina o secret NTFY_TOPIC e/ou TELEGRAM_BOT_TOKEN (veja o README).',
    );
  }
}

const summary = {
  ok: false,
  updatedAt: null,
  providers: 0,
  events: 0,
  alerts: [],
  ntfy: null,
  telegram: null,
  stateSaved: false,
};

try {
  assertConfig();

  const status = await fetchSefazStatus();
  const state = loadState();

  const { events, tracking } = diffStates(state, status, runtime);
  summary.events = events.length;

  // ---- Telegram: cadastros e comandos (antes dos alertas, para o recém-cadastrado já receber)
  let tgSubs = state.telegram?.subscribers ?? [];
  let tgOffset = state.telegram?.offset ?? 0;
  let tgReplies = 0;

  if (telegram.token) {
    try {
      const updates = await tg.getUpdates(telegram.token, tgOffset);
      if (updates.length) {
        const res = tg.processUpdates(
          updates,
          { offset: tgOffset, subscribers: tgSubs },
          tg.statusText(buildSnapshot(status, runtime)),
        );
        tgOffset = res.offset;
        tgSubs = res.subscribers;
        for (const r of res.replies) {
          if (!DRY_RUN) await tg.sendMessage(telegram.token, r.chatId, r.text);
          tgReplies++;
        }
      }
      summary.telegram = { subscribers: tgSubs.length, replies: tgReplies };
    } catch (err) {
      console.warn('[telegram] falha ao ler updates:', err.message);
      summary.telegram = { error: err.message };
    }
  }

  // ---- Alertas de queda / normalização
  let notification = null;
  if (events.length) {
    notification = buildNotification(events);
    summary.alerts = events.map((e) => `${e.kind}:${e.uf}:${e.service}`);

    if (ntfy.topic) {
      const r = await publish(ntfy, {
        ...notification,
        click: 'https://www.nfe.fazenda.gov.br/portal/disponibilidade.aspx',
      });
      summary.ntfy = { status: r.status };
    }

    if (telegram.token && tgSubs.length) {
      const r = await tg.broadcast(telegram.token, tgSubs, tg.alertText(notification));
      summary.telegram = { ...(summary.telegram ?? {}), sent: r.sent, failures: r.failures.length };
    }
  }

  // ---- Snapshot periódico (1x/hora) para o app mostrar o status atual
  // Usa o horário do último snapshot salvo no estado: o cron do Actions pode
  // atrasar, então "minuto atual" não é confiável.
  let lastSnapshot = Number(state.snapshotAt) || 0;
  const snapshotDue =
    FORCE_SNAPSHOT ||
    (runtime.snapshotEveryHour !== false && Date.now() - lastSnapshot >= 55 * 60 * 1000);

  if (snapshotDue && ntfy.topic) {
    const snap = buildSnapshot(status, runtime);
    await publish(ntfy, {
      ...snap,
      click: 'https://www.nfe.fazenda.gov.br/portal/disponibilidade.aspx',
    });
    lastSnapshot = Date.now();
    summary.snapshot = true;

    if (FORCE_SNAPSHOT && telegram.token && tgSubs.length) {
      const r = await tg.broadcast(telegram.token, tgSubs, tg.statusText(snap));
      summary.telegram = { ...(summary.telegram ?? {}), snapshotSent: r.sent };
    }
  }

  // ---- Persiste estado (só quando algo mudou -> o Actions só faz commit em mudança real)
  summary.stateSaved = saveState({
    version: 1,
    providers: status.providers,
    tracking,
    telegram: { offset: tgOffset, subscribers: tgSubs },
    ...(lastSnapshot ? { snapshotAt: lastSnapshot } : {}),
  });

  summary.ok = true;
  summary.updatedAt = status.updatedAt;
  summary.fetchedAt = status.fetchedAt;
  summary.providers = Object.keys(status.providers).length;

  const problems = Object.entries(status.providers)
    .flatMap(([uf, p]) => Object.entries(p).filter(([, v]) => v === 'down' || v === 'warn').map(([k, v]) => `${uf}:${k}=${v}`))
    .slice(0, 40);

  console.log(JSON.stringify({ ...summary, problems }, null, 2));

  if (!summary.updatedAt) {
    console.warn('[aviso] não foi possível ler o horário da última verificação do portal.');
  }
} catch (err) {
  console.error('[erro]', err.message);
  console.log(JSON.stringify({ ...summary, ok: false, error: err.message }, null, 2));
  process.exitCode = 1;
}
