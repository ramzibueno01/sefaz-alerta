import { spawnSync } from 'node:child_process';
import { getUpdates } from './lib/telegram.mjs';

const token = process.env.TELEGRAM_BOT_TOKEN;
if (!token) {
  console.error('sem TELEGRAM_BOT_TOKEN');
  process.exit(2);
}

const deadline = Date.now() + 15 * 60 * 1000;
console.log('Aguardando /start por ate 15 minutos...');

while (Date.now() < deadline) {
  try {
    const updates = await getUpdates(token, 0);
    const start = updates.find((u) => /^\/start(\s|@|$)/i.test((u.message?.text ?? '').trim()));
    if (start) {
      console.log('Recebi /start. Rodando o monitor...');
      const r = spawnSync(
        process.execPath,
        ['--use-system-ca', '--env-file=.env', 'monitor.mjs', '--force-snapshot'],
        { stdio: 'inherit' },
      );
      process.exit(r.status ?? 0);
    }
  } catch (err) {
    console.error('Telegram:', err.message);
  }
  await new Promise((r) => setTimeout(r, 10000));
}

console.log('Tempo esgotado sem /start.');
process.exit(0);
