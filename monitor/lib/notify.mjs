import { httpPostJson } from './http.mjs';

/**
 * Publica no ntfy usando o endpoint JSON (POST na raiz), que aceita UTF-8
 * em título/mensagem — diferente dos headers HTTP, que só aceitam ASCII.
 */
export async function publish(ntfy, payload) {
  const url = `${ntfy.server.replace(/\/+$/, '')}/`;
  const body = {
    topic: ntfy.topic,
    title: payload.title,
    message: payload.message,
    priority: payload.priority ?? 3,
    tags: payload.tags ?? [],
    ...(payload.click ? { click: payload.click } : {}),
  };

  const headers = {};
  if (ntfy.token) headers.Authorization = `Bearer ${ntfy.token}`;

  if (ntfy.dryRun) {
    console.log('[dry-run] ntfy ->', JSON.stringify(body, null, 2));
    return { status: 0, body: 'dry-run' };
  }

  const res = await httpPostJson(url, body, { headers });
  if (res.status < 200 || res.status >= 300) {
    throw new Error(`ntfy respondeu HTTP ${res.status}: ${res.body.slice(0, 300)}`);
  }
  return res;
}
