# Alerta SEFAZ

Monitor da disponibilidade dos serviços da **NF-e** (Portal Nacional da SEFAZ) com alertas no **Telegram** — e, opcionalmente, push no celular via **ntfy** e um app Android próprio.

O monitor roda de graça no GitHub Actions a cada poucos minutos, compara a situação atual com a última leitura e avisa quando algum serviço **cai** ou **volta ao normal**.

---

## O que ele faz

- Lê a página pública **“Consultar Disponibilidade”** do Portal Nacional da NF-e.
- Detecta, por UF e por serviço: **queda**, **instabilidade**, **recuperação** e **estabilização**.
- Envia **uma mensagem agrupada** por execução (não 27 mensagens soltas).
- No Telegram, responde aos comandos `/status`, `/parar` e `/ajuda`.
- Na primeira execução apenas registra o estado atual (evita disparar alertas falsos).
- Opcionalmente publica um resumo horário no **ntfy**, que o app Android transforma em notificação.

### Aviso importante sobre o intervalo

GitHub Actions tem cron mínimo de **5 minutos** e pode atrasar alguns minutos em horários de pico. Para alertas em tempo real de verdade, rode o monitor em um servidor/VPS com um agendador (veja [Rodar localmente](#rodar-localmente)).

---

## Estrutura

```
sefaz-alerta/
├── .github/workflows/
│   ├── sefaz-monitor.yml    # roda o monitor e commita o estado
│   └── build-apk.yml        # compila o app Android (opcional)
├── monitor/
│   ├── monitor.mjs          # ponto de entrada
│   ├── config.json          # serviços, tipos de alerta, cooldown
│   ├── lib/
│   │   ├── sefaz.mjs        # scraping do portal
│   │   ├── diff.mjs         # comparação e texto das mensagens
│   │   ├── telegram.mjs     # Bot API: updates, /start, /status, broadcast
│   │   ├── notify.mjs       # ntfy
│   │   └── http.mjs         # GET/POST com fallback de TLS
│   ├── state/status.json    # estado persistido (commitado pelo Actions)
│   └── test/                # testes com node:test
└── android/                 # app Android opcional (Kotlin, sem dependências)
```

---

## Pré-requisitos

- Uma conta no GitHub (para rodar no Actions) **ou** Node.js **20.13+** para rodar localmente.
- Um bot do Telegram.

---

## 1. Criar o bot no Telegram

1. Abra o Telegram e fale com o [@BotFather](https://t.me/BotFather).
2. Envie `/newbot`, escolha um nome e um usuário terminado em `bot` (ex.: `alerta_sefaz_bot`).
3. Copie o **token** que o BotFather devolve (formato `123456789:AA...`). Ele é secreto.

Não é preciso descobrir `chat_id` na mão: quando você enviar `/start` para o bot, o monitor salva seu chat automaticamente e passa a te avisar.

---

## 2. Publicar no GitHub

> Os workflows precisam estar em `.github/workflows` na **raiz do repositório**. Por isso, publique a pasta `sefaz-alerta` como um repositório próprio (não como subpasta de outro projeto).

1. Crie um repositório no GitHub. **Público** é o recomendado: o Actions fica ilimitado e o cron de 5 min roda de graça (o estado salvo guarda apenas `chatId` e telefone mascarado — veja [Privacidade](#privacidade-e-segurança)). Se preferir privado, veja [Ajustar a frequência](#ajustar-a-frequência).
2. Envie o conteúdo de `sefaz-alerta/` como raiz:

   ```bash
   cd sefaz-alerta
   git init
   git add .
   git commit -m "Monitor SEFAZ + Telegram"
   git branch -M main
   git remote add origin https://github.com/SEU_USUARIO/SEFAZ-ALERTA.git
   git push -u origin main
   ```

3. No repositório, abra **Settings → Secrets and variables → Actions** e cadastre:

   | Tipo   | Nome                   | Obrigatório | Para quê                                            |
   | ------ | ---------------------- | ----------- | --------------------------------------------------- |
   | Secret | `TELEGRAM_BOT_TOKEN`   | Sim         | Token do BotFather.                                 |
   | Secret | `NTFY_TOPIC`           | Não         | Tópico do ntfy usado pelo app Android.              |
   | Secret | `NTFY_TOKEN`           | Não         | Token, se usar um ntfy protegido.                   |
   | Variable | `NTFY_SERVER`        | Não         | Padrão `https://ntfy.sh`.                           |
   | Variable | `UF_FILTER`          | Não         | Ex.: `SP,RJ,MG`. Vazio = todas as UFs.              |
   | Variable | `TELEGRAM_BOT_USERNAME` | Não      | Nome do bot (sem `@`), embutido no APK.             |

4. Abra a aba **Actions**, habilite os workflows se necessário.
5. Em **Settings → Actions → General → Workflow permissions**, marque **Read and write permissions** — é o que permite o workflow commitar o `state/status.json` quando o status muda.
6. Rode o workflow **Monitor SEFAZ** uma vez em **Run workflow** (marque “Publicar agora um resumo”).
7. Envie `/start` para o seu bot no Telegram. Na execução seguinte (ou ao rodar manualmente) ele confirma o cadastro.

A partir daí o workflow roda sozinho pelo cron e faz commit apenas quando o estado muda ou chegam comandos novos.

### Ajustar a frequência

O padrão é **a cada 5 minutos** (`.github/workflows/sefaz-monitor.yml`):

```yaml
schedule:
  - cron: "*/5 * * * *"
```

- **Repositório público**: pode manter `*/5` — não consome minutos.
- **Repositório privado**: o plano gratuito tem 2.000 min/mês. Com `*/5` são ~8.640 execuções/mês e a cota estoura; use `*/15` (~960 execuções, ~700 min) ou `*/10` se as execuções ficarem curtas (~30 s).
- O cron do Actions pode atrasar alguns minutos em horários de pico — para tempo real de verdade, rode em uma VPS (veja [Rodar localmente](#rodar-localmente)).

---

## 3. Usar no Telegram

| Comando            | O que faz                                              |
| ------------------ | ------------------------------------------------------ |
| `/start`           | Cadastra o chat para receber alertas.                  |
| `/start 51999990000` | Igual, mas associa um telefone (opcional).           |
| `/status`          | Mostra a situação atual da SEFAZ.                      |
| `/parar` ou `/stop`| Cancela os alertas deste chat.                         |
| `/ajuda`           | Lista os comandos.                                     |

Exemplo de alerta:

> 🔴 **SEFAZ BA fora do ar**
>
> 🔴 BA · Autorização: FORA DO AR
> 🔴 BA · Status Serviço: FORA DO AR

Quando normaliza, chega a mensagem de recuperação com o tempo fora do ar.

---

## Configuração

### `monitor/config.json`

| Campo               | Padrão                          | Descrição                                                        |
| ------------------- | ------------------------------- | ---------------------------------------------------------------- |
| `ufs`               | `[]`                            | Lista de UFs monitoradas. Vazio = todas.                         |
| `services`          | 7 serviços                      | Serviços acompanhados (autorização, status, evento etc.).        |
| `kinds`             | `["queda","recuperado"]`        | Tipos que geram alerta. Também existem `instabilidade` e `estabilizado`. |
| `cooldownMinutes`   | `10`                            | Evita repetir alerta de queda para o mesmo serviço nesse intervalo. |
| `snapshotEveryHour` | `true`                          | Publica um resumo no ntfy cerca de 1x/hora (55 min desde o último). Serve para o app mostrar o status atual. |

### Variáveis de ambiente

| Variável             | Padrão                | Descrição                                              |
| -------------------- | --------------------- | ------------------------------------------------------ |
| `TELEGRAM_BOT_TOKEN` | —                     | Token do bot. Sem ele o Telegram fica desligado.       |
| `NTFY_TOPIC`         | —                     | Tópico do ntfy (push no app).                          |
| `NTFY_SERVER`        | `https://ntfy.sh`     | Servidor ntfy.                                         |
| `NTFY_TOKEN`         | —                     | Bearer token do ntfy.                                  |
| `UF_FILTER`          | —                     | Filtra UFs; sobrepõe `config.json`.                    |
| `STATE_FILE`         | `state/status.json`   | Caminho do estado.                                     |
| `DRY_RUN`            | `0`                   | `1` simula sem enviar nem gravar.                      |
| `FORCE_SNAPSHOT`     | `0`                   | `1` publica o resumo agora.                            |

---

## Rodar localmente

```powershell
cd monitor
node --test                       # roda os testes
node monitor.mjs --dry-run        # lê o portal e mostra o resultado, sem enviar nada
```

Para enviar de verdade, informe o token (PowerShell):

```powershell
$env:TELEGRAM_BOT_TOKEN = "123456789:AA..."
node monitor.mjs
```

Ou use um arquivo `.env` (Node 20.6+):

```powershell
Copy-Item .env.example .env
# edite o .env e depois:
node --env-file=.env monitor.mjs
```

No Linux/macOS, use `TELEGRAM_BOT_TOKEN=... node monitor.mjs` ou `node --env-file=.env monitor.mjs`.

> Dica: `--use-system-ca` ajuda quando o Node não confia no certificado do portal (comum em redes corporativas com proxy). No Actions não é necessário.

### Rodar de forma contínua no Windows

Agende no **Task Scheduler** a cada 10 minutos:

```
node "C:\caminho\para\sefaz-alerta\monitor\monitor.mjs"
```

Defina `TELEGRAM_BOT_TOKEN` nas variáveis de ambiente do usuário para o agendador enxergar. Para respostas mais rápidas aos comandos, rode em um servidor e diminua o intervalo.

---

## App Android (opcional)

O app não é necessário para receber alertas no Telegram. Ele serve para ter o status e o histórico na tela e receber push do **ntfy** em segundo plano.

Quando o celular fica sem rede ou desligado, ao reconectar o app busca as últimas 48h, preenche o histórico e avisa sobre os alertas que chegou a perder (sem repetir os já vistos).

1. Cadastre a variable `TELEGRAM_BOT_USERNAME` e o secret `NTFY_TOPIC`.
2. Rode o workflow **Build APK** (Actions → Build APK → Run workflow).
3. Baixe o artefato `alerta-sefaz-apk` e instale `alerta-sefaz.apk` (ou use o `dist/alerta-sefaz.apk` gerado localmente).
4. No app: informe o mesmo tópico do `NTFY_TOPIC`, ative o monitoramento e, se quiser Telegram, informe o nome do bot e o telefone e toque em **Cadastrar no Telegram** (o Telegram abre; toque em **Iniciar** uma vez).
5. Autorize notificações e a isenção de bateria (o Android pode matar serviços em segundo plano).

### Manter o app vivo

O app usa um *foreground service* com notificação fixa (“Monitorando a SEFAZ em segundo plano”), reconecta sozinho e volta no boot. Ainda assim, fabricantes agressivos matam o processo:

- **Android 12+**: Configurações → Apps → Alerta SEFAZ → Bateria → **Sem restrições**.
- **Xiaomi/Redmi/Poco**: ative **Autostart** e desative a economia de bateria para o app.
- **Samsung**: Bateria → uso em segundo plano → **Nunca suspender**.
- **Huawei**: Apps → Alerta SEFAZ → Gerenciamento de energia → **Gerenciar manualmente**, permita execução automática e em segundo plano.

Se o aparelho matar o serviço de qualquer forma, os alertas do Telegram continuam chegando.

> **Privacidade do APK:** o build embute o `NTFY_TOPIC` para o campo já vir preenchido. Quem tiver o arquivo consegue ler o tópico (e, no `ntfy.sh` público, publicar mensagens falsas). Para uso interno é aceitável; se o APK circular fora do time, compile sem `-PntfyTopic=...` e digite o tópico em cada celular.

---

## Como funciona a detecção

Cada célula do portal vira um estado:

| Bolinha | Estado | Significado        |
| ------- | ------ | ------------------ |
| verde   | `ok`   | operando           |
| amarela | `warn` | instável / atenção |
| vermelha| `down` | fora do ar         |

O estado anterior fica em `monitor/state/status.json`. A cada execução:

1. O portal é lido e o carimbo “Última Verificação” vira `updatedAt`.
2. Serviços que mudaram de estado geram eventos.
3. Eventos viram uma mensagem agrupada e vão para os canais configurados.
4. O novo estado é salvo (e commitado pelo Actions).

`cooldownMinutes` impede repetir “queda” para o mesmo serviço logo depois de outro alerta. O primeiro contato de cada UF/serviço só semeia o estado, sem notificar.

---

## Privacidade e segurança

- O `state/status.json` guarda o `chatId` do Telegram e, se você usar `/start <telefone>`, o telefone **mascarado** (DDD + 4 últimos dígitos). Em repositório público isso mantém o número fora do histórico do Git; se quiser sigilo total, use repositório privado.
- O token do bot fica em **Secrets**, nunca no código.
- Tópicos do `ntfy.sh` público são legíveis por quem souber o nome. Use um tópico aleatório (ex.: `sefaz-alibem-8f3c2a`) ou um ntfy com autenticação.
- O monitor é não oficial: depende da página pública do portal e pode parar se o layout mudar.

---

## Solução de problemas

| Sintoma | Provável causa / solução |
| ------- | ------------------------ |
| `Tabela de disponibilidade não encontrada` | O portal mudou o HTML. Rode `node monitor.mjs --dry-run` e ajuste `lib/sefaz.mjs`. |
| Erro de certificado / TLS | Rode com `node --use-system-ca monitor.mjs`. |
| Nenhuma mensagem no Telegram | Confira o secret `TELEGRAM_BOT_TOKEN`, se você enviou `/start` e veja os logs do workflow. |
| `/status` demora | O cron do Actions roda a cada 10 min; o comando só é lido na próxima execução. |
| Workflow não roda sozinho | Habilite Actions no repositório, confira o branch padrão e se o cron está na raiz `.github/workflows`. |
| Cota do Actions estourou | Aumente o intervalo do cron ou rode em um servidor próprio. |
| App não recebe push | O tópico do app precisa ser idêntico ao `NTFY_TOPIC`; verifique a conexão e a isenção de bateria. |

---

## Testes

```bash
cd monitor
node --test
```

Cobrem o parser da página (bolinhas, tempo médio, data de Brasília), a detecção de queda/recuperação com duração, cooldown, filtro por UF e o texto das notificações.
