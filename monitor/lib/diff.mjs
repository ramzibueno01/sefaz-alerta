/**
 * Compara o estado atual com o salvo e devolve:
 *  - events: transições que devem virar notificação
 *  - tracking: o novo mapa de rastreio (entrou em X quando, último alerta)
 *
 * Só existem dois avisos: "queda" (o serviço ficou vermelho) e "recuperado"
 * (o serviço deixou de estar vermelho). Instabilidade (amarelo) não notifica,
 * para não avisar a cada verificação quando o portal fica alternando.
 *
 * O primeiro contato com um UF/serviço apenas registra o estado, sem alertar
 * (evita 27 notificações no primeiro run).
 */
export function diffStates(prev, next, cfg, nowMs = Date.now()) {
  const services = cfg.services ?? Object.keys(next.providers[Object.keys(next.providers)[0]] ?? {});
  const kinds = new Set(cfg.kinds ?? ['queda', 'recuperado']);
  const cooldownMs = Math.max(0, Number(cfg.cooldownMinutes ?? 10)) * 60_000;
  const ufFilter = (cfg.ufs ?? []).map((u) => u.toUpperCase());
  const at = next.updatedAt ?? new Date(nowMs).toISOString();

  const prevProviders = prev?.providers ?? {};
  const tracking = JSON.parse(JSON.stringify(prev?.tracking ?? {}));
  const events = [];

  for (const [uf, current] of Object.entries(next.providers)) {
    if (ufFilter.length && !ufFilter.includes(uf)) continue;
    const before = prevProviders[uf];

    for (const svc of services) {
      const to = current[svc];
      if (to == null || to === 'na') continue;

      const from = before?.[svc];
      const key = `${uf}::${svc}`;
      const t = tracking[key] ?? { state: from ?? to, since: at, lastAlertAt: null };

      // Primeiro contato: apenas semeia o estado.
      if (from == null || from === 'na') {
        t.state = to;
        t.since = at;
        tracking[key] = t;
        continue;
      }

      if (from === to) {
        tracking[key] = t;
        continue;
      }

      const since = t.since;
      let kind;

      // Só interessa o vermelho: entrou em "down" (queda) ou saiu de "down"
      // (recuperado). ok <-> warn é instabilidade; atualiza o estado, mas não
      // gera notificação.
      if (to === 'down') {
        kind = 'queda';
      } else if (from === 'down') {
        kind = 'recuperado';
      } else {
        t.state = to;
        t.since = at;
        tracking[key] = t;
        continue;
      }

      if (kinds.has(kind)) {
        const cooldownHit =
          kind === 'queda' &&
          cooldownMs > 0 &&
          t.lastAlertAt &&
          nowMs - Date.parse(t.lastAlertAt) < cooldownMs;

        if (!cooldownHit) {
          events.push({
            kind,
            uf,
            service: svc,
            from,
            to,
            since,
            at,
            durationMs: from !== 'ok' && since ? Date.parse(at) - Date.parse(since) : null,
          });
          if (kind === 'queda' || kind === 'instabilidade') t.lastAlertAt = at;
        }
      }

      t.state = to;
      t.since = at;
      tracking[key] = t;
    }
  }

  return { events, tracking };
}

/** Agrupa eventos em uma notificação única por execução. */
export function buildNotification(events, { locale = 'pt-BR' } = {}) {
  const down = events.filter((e) => e.kind === 'queda');
  const up = events.filter((e) => e.kind === 'recuperado');
  const isContingencia = (e) => e.service === 'autorizacao';

  const fmtDur = (ms) => {
    if (!ms || ms < 0) return null;
    const min = Math.round(ms / 60_000);
    if (min < 60) return `${Math.max(1, min)} min`;
    const h = Math.floor(min / 60);
    return `${h}h${String(min % 60).padStart(2, '0')}`;
  };

  const lines = [];
  for (const e of down) {
    lines.push(
      `🔴 ${e.uf} · ${label(e.service)}: FORA DO AR${isContingencia(e) ? ' — em contingência' : ''}`,
    );
  }
  for (const e of up) {
    const d = fmtDur(e.durationMs);
    lines.push(
      `🟢 ${e.uf} · ${label(e.service)}: normalizado` +
        `${isContingencia(e) ? ' — saiu da contingência' : ''}${d ? ` (ficou ${d} fora)` : ''}`,
    );
  }

  const contDown = down.filter(isContingencia);
  const contUp = up.filter(isContingencia);

  let title;
  if (contDown.length) {
    const ufs = [...new Set(contDown.map((e) => e.uf))];
    title =
      ufs.length === 1
        ? `SEFAZ ${ufs[0]} em contingência`
        : `SEFAZ: contingência em ${ufs.slice(0, 4).join(', ')}${ufs.length > 4 ? '…' : ''}`;
  } else if (down.length) {
    const ufs = [...new Set(down.map((e) => e.uf))];
    title =
      down.length === 1
        ? `SEFAZ ${ufs[0]} fora do ar`
        : `SEFAZ: ${down.length} serviços fora do ar (${ufs.slice(0, 4).join(', ')}${ufs.length > 4 ? '…' : ''})`;
  } else if (contUp.length) {
    const ufs = [...new Set(contUp.map((e) => e.uf))];
    title =
      ufs.length === 1
        ? `SEFAZ ${ufs[0]} saiu da contingência`
        : `SEFAZ: contingência encerrada em ${ufs.slice(0, 4).join(', ')}${ufs.length > 4 ? '…' : ''}`;
  } else if (up.length) {
    title = up.length === 1 ? `SEFAZ ${up[0].uf} normalizada` : `SEFAZ: ${up.length} serviços normalizados`;
  } else {
    title = 'SEFAZ: status atualizado';
  }

  return {
    title,
    message: lines.join('\n'),
    priority: down.length ? 5 : up.length ? 3 : 4,
    tags: down.length ? ['rotating_light'] : up.length ? ['white_check_mark'] : ['warning'],
  };
}

const LABELS = {
  autorizacao: 'Autorização',
  retornoAutorizacao: 'Retorno Autorização',
  inutilizacao: 'Inutilização',
  consultaProtocolo: 'Consulta Protocolo',
  statusServico: 'Status Serviço',
  consultaCadastro: 'Consulta Cadastro',
  recebimentoEvento: 'Recepção Evento',
};
function label(svc) {
  return LABELS[svc] ?? svc;
}

/** Resumo compacto do estado para a mensagem de "snapshot". */
export function buildSnapshot(next, cfg) {
  const ufFilter = (cfg.ufs ?? []).map((u) => u.toUpperCase());
  const services = cfg.services ?? [];
  const problems = [];

  for (const [uf, prov] of Object.entries(next.providers)) {
    if (ufFilter.length && !ufFilter.includes(uf)) continue;
    for (const svc of services) {
      const st = prov[svc];
      if (st === 'down') {
        problems.push(`🔴 ${uf} · ${label(svc)}${svc === 'autorizacao' ? ' (contingência)' : ''}`);
      } else if (st === 'warn') {
        problems.push(`🟡 ${uf} · ${label(svc)}`);
      }
    }
  }

  const when = next.updatedAt
    ? new Date(next.updatedAt).toLocaleTimeString('pt-BR', {
        timeZone: 'America/Sao_Paulo',
        hour: '2-digit',
        minute: '2-digit',
      })
    : '--:--';

  return {
    title: `Status SEFAZ ${when}`,
    message: problems.length
      ? `${problems.length} ponto(s) de atenção:\n${problems.join('\n')}`
      : '🟢 Todos os serviços monitorados estão operando normalmente.',
    priority: 1,
    tags: ['snapshot'],
  };
}
