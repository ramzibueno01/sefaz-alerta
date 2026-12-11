import { httpPostJson } from './http.mjs';

const apiUrl = (token, method) => `https://api.telegram.org/bot${token}/${method}`;

async function call(token, method, payload) {
  const res = await httpPostJson(apiUrl(token, method), payload);
  let json;
  try {
    json = JSON.parse(res.body);
  } catch {
    throw new Error(`Telegram ${method}: resposta inválida (HTTP ${res.status})`);
  }
  if (!json.ok) throw new Error(`Telegram ${method}: ${json.description ?? 'erro desconhecido'}`);
  return json.result;
}

export const getUpdates = (token, offset) =>
  call(token, 'getUpdates', {
    offset,
    timeout: 0,
    limit: 100,
    allowed_updates: ['message'],
  });

export async function sendMessage(token, chatId, text) {
  return call(token, 'sendMessage', {
    chat_id: chatId,
    text: text.slice(0, 4096),
    disable_web_page_preview: true,
  });
}

const onlyDigits = (s) => String(s ?? '').replace(/\D/g, '');

function prettyPhone(phone) {
  const d = onlyDigits(phone);
  if (d.length === 13) return `+${d.slice(0, 2)} (${d.slice(2, 4)}) ${d.slice(4, 9)}-${d.slice(9)}`;
  if (d.length === 12) return `+${d.slice(0, 2)} (${d.slice(2, 4)}) ${d.slice(4, 8)}-${d.slice(8)}`;
  if (d.length === 11) return `(${d.slice(0, 2)}) ${d.slice(2, 7)}-${d.slice(7)}`;
  return d ? `+${d}` : '';
}

/**
 * O estado é commitado no repositório, então guardamos apenas uma versão
 * mascarada do telefone (DDD + 4 últimos dígitos). Serve para o time se
 * reconhecer na lista, sem expor o número completo em um repositório público.
 */
function maskPhone(phone) {
  const d = onlyDigits(phone);
  if (d.length < 8) return '';
  const last4 = d.slice(-4);
  if (d.length === 13) return `+${d.slice(0, 2)} (${d.slice(2, 4)}) \u2022\u2022\u2022\u2022\u2022-${last4}`;
  if (d.length === 12) return `+${d.slice(0, 2)} (${d.slice(2, 4)}) \u2022\u2022\u2022\u2022-${last4}`;
  if (d.length === 11) return `(${d.slice(0, 2)}) \u2022\u2022\u2022\u2022\u2022-${last4}`;
  return `\u2022\u2022\u2022\u2022-${last4}`;
}

/**
 * Interpreta os updates do Telegram:
 *  /start <telefone>  -> cadastra o chat
 *  /parar | /stop     -> remove o chat
 *  /status            -> responde com o status atual (delegado ao chamador)
 */
export function processUpdates(updates, state, currentStatus) {
  const subscribers = [...(state.subscribers ?? [])];
  const replies = [];
  let offset = state.offset ?? 0;

  const find = (chatId) => subscribers.findIndex((s) => s.chatId === chatId);

  for (const u of updates) {
    offset = Math.max(offset, (u.update_id ?? 0) + 1);
    const msg = u.message;
    if (!msg?.chat?.id) continue;

    const chatId = msg.chat.id;
    const raw = (msg.text ?? '').trim();
    if (!raw.startsWith('/')) continue;

    const [command, ...rest] = raw.split(/\s+/);
    const cmd = command.replace(/@.*$/, '').toLowerCase();
    const payload = rest.join(' ');

    if (cmd === '/start') {
      const phone = onlyDigits(payload);
      const idx = find(chatId);
      const entry = {
        chatId,
        phone: phone ? maskPhone(phone) : subscribers[idx]?.phone || '',
        since: subscribers[idx]?.since ?? new Date().toISOString(),
      };
      if (idx >= 0) subscribers[idx] = entry;
      else subscribers.push(entry);

      replies.push({
        chatId,
        text:
          `✅ Cadastro confirmado${phone ? ` para ${prettyPhone(phone)}` : ''}.\n\n` +
          `Você vai receber aqui um alerta quando algum serviço da SEFAZ cair e outro quando voltar ao normal.\n\n` +
          `Comandos: /status (situação agora) · /parar (cancelar alertas)`,
      });
    } else if (cmd === '/parar' || cmd === '/stop') {
      const idx = find(chatId);
      if (idx >= 0) subscribers.splice(idx, 1);
      replies.push({ chatId, text: '🔕 Alertas cancelados. Envie /start quando quiser voltar a receber.' });
    } else if (cmd === '/status') {
      replies.push({ chatId, text: currentStatus ?? 'Ainda não tenho uma leitura da SEFAZ.' });
    } else if (cmd === '/ajuda' || cmd === '/help') {
      replies.push({
        chatId,
        text: 'Comandos disponíveis:\n/status — situação atual da SEFAZ\n/parar — cancelar alertas\n/start — reativar alertas',
      });
    }
  }

  return { offset, subscribers, replies };
}

export function statusText(snapshot) {
  return `${snapshot.title}\n\n${snapshot.message}`;
}

export function alertText(notification) {
  return `${notification.title}\n\n${notification.message}`;
}

export async function broadcast(token, subscribers, text) {
  let sent = 0;
  const failures = [];
  for (const s of subscribers) {
    try {
      await sendMessage(token, s.chatId, text);
      sent++;
    } catch (err) {
      failures.push({ chatId: s.chatId, error: err.message });
    }
  }
  return { sent, failures };
}
