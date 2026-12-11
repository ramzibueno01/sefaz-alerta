import test from 'node:test';
import assert from 'node:assert/strict';
import { parseDisponibilidade } from '../lib/sefaz.mjs';

// Trecho reduzido da página real "Consultar Disponibilidade" do Portal Nacional.
const HTML = `
<table class="tabelaListagemDados" id="ctl00_ContentPlaceHolder1_gdvDisponibilidade2">
  <caption>
    Visão Geral de Disponibilidade dos Serviços<br/>
    <span class='fonte10'> - Última Verificação: 11/12/2026 17:28:16<br/><br/> - WebServices Versão 4.00</span>
  </caption>
  <tr>
    <th scope="col">Autorizador</th>
    <th scope="col">Autorização4</th>
    <th scope="col">Retorno Autorização4</th>
    <th scope="col">Inutilização4</th>
    <th scope="col">Consulta Protocolo4</th>
    <th scope="col">Status Serviço4</th>
    <th scope="col">Tempo M&#233;dio</th>
    <th scope="col">Consulta Cadastro4</th>
    <th scope="col">Recepção Evento4</th>
  </tr>
  <tr class="linhaImparCentralizada">
    <td>SP</td>
    <td><img src="imagens/bola_verde_P.png"></td>
    <td><img src="imagens/bola_verde_P.png"></td>
    <td><img src="imagens/bola_verde_P.png"></td>
    <td><img src="imagens/bola_verde_P.png"></td>
    <td><img src="imagens/bola_verde_P.png"></td>
    <td>1.234</td>
    <td><img src="imagens/bola_amarela_P.png"></td>
    <td><img src="imagens/bola_verde_P.png"></td>
  </tr>
  <tr class="linhaParCentralizada">
    <td>BA</td>
    <td><img src="imagens/bola_vermelho_P.png"></td>
    <td><img src="imagens/bola_vermelho_P.png"></td>
    <td><img src="imagens/bola_vermelho_P.png"></td>
    <td><img src="imagens/bola_vermelho_P.png"></td>
    <td><img src="imagens/bola_vermelho_P.png"></td>
    <td>--</td>
    <td><img src="imagens/bola_vermelho_P.png"></td>
    <td><img src="imagens/bola_vermelho_P.png"></td>
  </tr>
  <tr class="linhaImparCentralizada">
    <td>SVC-AN</td>
    <td><img src="imagens/bola_verde_P.png"></td>
    <td><img src="imagens/bola_verde_P.png"></td>
    <td><img src="imagens/bola_verde_P.png"></td>
    <td><img src="imagens/bola_verde_P.png"></td>
    <td><img src="imagens/bola_verde_P.png"></td>
    <td>--</td>
    <td><img src="imagens/bola_verde_P.png"></td>
    <td><img src="imagens/bola_verde_P.png"></td>
  </tr>
</table>
`;

test('extrai o horário da última verificação em ISO (Brasília)', () => {
  const status = parseDisponibilidade(HTML);
  assert.equal(status.updatedAt, '2026-12-11T17:28:16-03:00');
});

test('mapeia as colunas da tabela para as chaves internas', () => {
  const { providers } = parseDisponibilidade(HTML);

  assert.deepEqual(providers.SP, {
    autorizacao: 'ok',
    retornoAutorizacao: 'ok',
    inutilizacao: 'ok',
    consultaProtocolo: 'ok',
    statusServico: 'ok',
    tempoMedio: 1.234,
    consultaCadastro: 'warn',
    recebimentoEvento: 'ok',
  });

  assert.equal(providers.BA.autorizacao, 'down');
  assert.equal(providers.BA.tempoMedio, null);
  assert.equal(providers['SVC-AN'].statusServico, 'ok');
});

test('ignora linhas que não são autorizadores', () => {
  const { providers } = parseDisponibilidade(HTML);
  assert.deepEqual(Object.keys(providers), ['SP', 'BA', 'SVC-AN']);
});

test('falha de forma explícita quando a tabela não existe', () => {
  assert.throws(() => parseDisponibilidade('<html></html>'), /Tabela de disponibilidade/);
});
