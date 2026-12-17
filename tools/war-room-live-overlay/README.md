# WAR ROOM LIVE Overlay (protótipo do painel OBS)

Renderer independente, sem bibliotecas externas. Não controla o OBS nem publica transmissão. Este candidato **não inclui** servidor loopback, hooks de combate, cálculo contábil ou empacotamento no instalador; é a primeira etapa do painel do cliente. Não adicionar à cena ao vivo até integrar e testar os dados reais.

- Preview fictício explícito: abrir `overlay.html?preview=1` em um navegador com `overlay.js` ao lado; o painel identifica os valores como demonstração. Sem parâmetro de preview, não exibe números fictícios.
- Teste: `node overlay.test.js`.
- Integração final: servir HTML, JS e `stats.json` na mesma origem de **loopback**, somente local ao PC que roda o OBS. Sem acesso da rede LAN, sem CORS público, sem API que permita ações no jogo e sem envio do ledger. O Browser Source do OBS deve usar a URL local do cliente. Tamanho inicial de homologação 1920 x 150, adaptar ao espaço já reservado na cena WAR ROOM LIVE, não cobrir minimapa ou jogo.
- Contrato JSON do produtor (campos habilitados individualmente pelo jogador; exemplo fictício):
```json
{"version":1,"updatedAt":1797540000000,"show":{"kills":true,"deaths":true,"loot":true,"profit":true},"metrics":{"kills":24,"deaths":3,"loot":8600000,"profit":4250000}}
```
- `updatedAt` em Unix ms UTC, válido por até 5 segundos; o renderer esconde números se local API estiver indisponível. Ocultar métrica significa omiti-la no produtor e no renderer; não autorizada por default. `null` representa falta de evidência, não zero.
- `kills`/`deaths` confirmadas do personagem ativo, deduplicadas; `loot` é valor estimado de saques pessoais (prata); `profit` é lucro realizado em prata (receita líquida menos custo atribuído ao item vendido). Não entregar valores de fluxo de caixa como lucro, não somar loot e profit. Quando histórico de custo está incompleto, enviar `null` e não inventar.
- Sessão de contagem local com reset manual e troca de personagem sem mistura; hooks no cliente, sem duplicar captação, não bloquear thread de captura. A BTV só retransmite o vídeo composto.
- Não expor nome de jogador, saldo, item de compra privada, destinatário, transação, token ou dados de conta no JSON.
