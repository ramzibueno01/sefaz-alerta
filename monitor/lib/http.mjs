import https from 'node:https';
import { URL } from 'node:url';

const UA =
  'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 ' +
  '(KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36';

const TLS_CODES = /CERT|SELF_SIGNED|UNABLE_TO_VERIFY|UNABLE_TO_GET_ISSUER|altnames|EPROTO/i;

/**
 * GET simples com timeout e fallback de TLS.
 *
 * O portal da SEFAZ às vezes devolve a cadeia de certificados incompleta.
 * Navegadores e Java completam a cadeia sozinhos, mas o OpenSSL do Node não.
 * Como só lemos uma página pública de status, no pior caso repetimos a
 * requisição sem validar a cadeia — e avisamos no log.
 */
export function httpGet(url, { headers = {}, timeout = 25000 } = {}) {
  return new Promise((resolve, reject) => {
    const attempt = (strict) => {
      let req;
      try {
        req = https.get(
          url,
          {
            headers: { 'User-Agent': UA, 'Accept-Language': 'pt-BR,pt;q=0.9', ...headers },
            rejectUnauthorized: strict,
            timeout,
          },
          (res) => {
            const chunks = [];
            res.on('data', (c) => chunks.push(c));
            res.on('end', () => {
              resolve({
                status: res.statusCode,
                headers: res.headers,
                body: Buffer.concat(chunks).toString('utf8'),
              });
            });
          },
        );
      } catch (err) {
        return reject(err);
      }

      req.on('timeout', () => req.destroy(new Error('timeout na requisição a ' + url)));
      req.on('error', (err) => {
        if (strict && TLS_CODES.test(String(err.code || err.message))) {
          console.warn(
            `[http] TLS estrito falhou (${err.code || err.message}); repetindo sem validar a cadeia de ${new URL(url).host}`,
          );
          return attempt(false);
        }
        reject(err);
      });
    };

    attempt(true);
  });
}

/** POST JSON (usado para publicar no ntfy). */
export function httpPostJson(url, payload, { headers = {}, timeout = 20000 } = {}) {
  return new Promise((resolve, reject) => {
    const body = Buffer.from(JSON.stringify(payload), 'utf8');
    const u = new URL(url);
    const req = https.request(
      {
        hostname: u.hostname,
        port: u.port || 443,
        path: u.pathname + u.search,
        method: 'POST',
        timeout,
        headers: {
          'User-Agent': 'sefaz-alerta/1.0',
          'Content-Type': 'application/json; charset=utf-8',
          'Content-Length': body.length,
          ...headers,
        },
      },
      (res) => {
        const chunks = [];
        res.on('data', (c) => chunks.push(c));
        res.on('end', () =>
          resolve({ status: res.statusCode, body: Buffer.concat(chunks).toString('utf8') }),
        );
      },
    );
    req.on('timeout', () => req.destroy(new Error('timeout no POST para ' + url)));
    req.on('error', reject);
    req.end(body);
  });
}
