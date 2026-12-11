import { httpGet } from './http.mjs';

export const DISPONIBILIDADE_URL =
  'https://www.nfe.fazenda.gov.br/portal/disponibilidade.aspx?AspxAutoDetectCookieSupport=1';

/** Nomes das colunas do portal -> chave interna usada pelo monitor e pelo app. */
const COLUMN_TO_KEY = {
  autorizacao4: 'autorizacao',
  retornoautorizacao4: 'retornoAutorizacao',
  inutilizacao4: 'inutilizacao',
  consultaprotocolo4: 'consultaProtocolo',
  statusservico4: 'statusServico',
  tempomedio: 'tempoMedio',
  consultacadastro4: 'consultaCadastro',
  recepcaoevento4: 'recebimentoEvento',
};

export const SERVICE_LABELS = {
  autorizacao: 'Autorização',
  retornoAutorizacao: 'Retorno Autorização',
  inutilizacao: 'Inutilização',
  consultaProtocolo: 'Consulta Protocolo',
  statusServico: 'Status Serviço',
  consultaCadastro: 'Consulta Cadastro',
  recebimentoEvento: 'Recepção Evento',
};

export const RANK = { ok: 0, warn: 1, down: 2 };

const ENTITIES = { amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", nbsp: ' ' };

function decodeEntities(s) {
  return s
    .replace(/&#(\d+);/g, (_, d) => String.fromCodePoint(Number(d)))
    .replace(/&#x([0-9a-f]+);/gi, (_, h) => String.fromCodePoint(parseInt(h, 16)))
    .replace(/&([a-z]+);/gi, (m, name) => ENTITIES[name.toLowerCase()] ?? m);
}

function text(html) {
  return decodeEntities(html.replace(/<[^>]*>/g, ' ')).replace(/\s+/g, ' ').trim();
}

/** "Autorização4" -> "autorizacao4" (sem acento, minúsculo, só alfanumérico). */
function norm(s) {
  return s
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase()
    .replace(/[^a-z0-9]/g, '');
}

function cellState(cellHtml) {
  if (/bola_verde/i.test(cellHtml)) return 'ok';
  if (/bola_amarela/i.test(cellHtml)) return 'warn';
  if (/bola_vermelho/i.test(cellHtml)) return 'down';
  return 'na';
}

/** "11/12/2026 17:20:00" (horário de Brasília, UTC-3, sem horário de verão) -> ISO. */
function parseBrasiliaDate(d) {
  const m = /(\d{2})\/(\d{2})\/(\d{4})\s+(\d{2}):(\d{2}):(\d{2})/.exec(d);
  if (!m) return null;
  const [, dd, mm, yyyy, hh, mi, ss] = m;
  return `${yyyy}-${mm}-${dd}T${hh}:${mi}:${ss}-03:00`;
}

/**
 * Extrai o estado de cada autorizador a partir do HTML da página
 * "Consultar Disponibilidade" do Portal Nacional da NF-e.
 */
export function parseDisponibilidade(html) {
  const table = /id="ctl00_ContentPlaceHolder1_gdvDisponibilidade2"[\s\S]*?<\/table>/i.exec(html);
  if (!table) throw new Error('Tabela de disponibilidade não encontrada no HTML do portal');

  const rows = [...table[0].matchAll(/<tr[^>]*>([\s\S]*?)<\/tr>/gi)].map((r) => r[1]);
  if (rows.length < 2) throw new Error('Tabela de disponibilidade sem linhas de dados');

  const headerCells = [...rows[0].matchAll(/<th[^>]*>([\s\S]*?)<\/th>/gi)].map((c) => text(c[1]));
  const columns = headerCells.map((h) => COLUMN_TO_KEY[norm(h)] ?? null);
  if (!columns.includes('statusServico')) throw new Error('Coluna "Status Serviço" não encontrada');

  const providers = {};
  for (const row of rows.slice(1)) {
    const cells = [...row.matchAll(/<td[^>]*>([\s\S]*?)<\/td>/gi)].map((c) => c[1]);
    if (cells.length < 2) continue;

    const uf = text(cells[0]).toUpperCase();
    if (!/^[A-Z]{2,6}(-[A-Z]{2})?$/.test(uf)) continue;

    const entry = {};
    columns.forEach((key, i) => {
      if (!key) return;
      const cell = cells[i];
      if (cell == null) return;
      // "Tempo Médio" é numérico (ou "-" quando indisponível), não é uma bolinha.
      if (key === 'tempoMedio') {
        const t = text(cell);
        entry.tempoMedio = /^\d+([.,]\d+)?$/.test(t) ? Number(t.replace(',', '.')) : null;
        return;
      }
      entry[key] = cellState(cell);
    });
    providers[uf] = entry;
  }

  if (Object.keys(providers).length === 0) {
    throw new Error('Nenhum autorizador extraído da tabela de disponibilidade');
  }

  // O carimbo fica no <caption>, ex.: "- Última Verificação: 11/12/2026 17:28:16".
  // Buscamos no HTML decodificado (sem normalizar), pois a data usa "/" e ":".
  const stamp = /ltima\s+verifica[^:]*:\s*(\d{2}\/\d{2}\/\d{4}\s+\d{2}:\d{2}:\d{2})/i.exec(
    decodeEntities(html).replace(/\s+/g, ' '),
  );

  return {
    updatedAt: stamp ? parseBrasiliaDate(stamp[1]) : null,
    providers,
    rawHeader: headerCells,
  };
}

export async function fetchSefazStatus() {
  const res = await httpGet(DISPONIBILIDADE_URL, {
    headers: { Cookie: 'AspxAutoDetectCookieSupport=1', Accept: 'text/html,*/*' },
  });
  if (res.status !== 200) throw new Error(`Portal da SEFAZ respondeu HTTP ${res.status}`);
  const parsed = parseDisponibilidade(res.body);
  parsed.fetchedAt = new Date().toISOString();
  return parsed;
}
