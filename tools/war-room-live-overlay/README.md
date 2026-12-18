# WAR ROOM LIVE · painel integrado ao OBS

Renderer embarcado no Combat Client, sem bibliotecas externas. Não controla o OBS nem publica transmissão. Usa o servidor local e as métricas existentes; não muda como os dados são capturados ou calculados.

- Preview fictício explícito: abrir `overlay.html?preview=1` em um navegador com `overlay.js` ao lado; o painel identifica os valores como demonstração. Sem parâmetro de preview, não exibe números fictícios.
- Teste: `node overlay.test.js`.
- Integração final: servir HTML, JS e `stats.json` na mesma origem de **loopback**, somente local ao PC que roda o OBS. Sem acesso da rede LAN, sem CORS público, sem API que permita ações no jogo e sem envio do ledger. O Browser Source do OBS deve usar a URL local do cliente. Ajuste ao espaço reservado na cena WAR ROOM LIVE, sem cobrir minimapa ou jogo.
- Contrato JSON do produtor (campos habilitados individualmente pelo jogador; exemplo fictício):
```json
{"version":1,"updatedAt":1797540000000,"show":{"kills":true,"deaths":true,"loot":true,"profit":true},"metrics":{"kills":24,"deaths":3,"loot":8600000,"profit":4250000}}
```
- `updatedAt` em Unix ms UTC, válido por até 5 segundos; o renderer esconde números se local API estiver indisponível. Ocultar métrica significa omiti-la no produtor e no renderer; não autorizada por default. `null` representa falta de evidência, não zero.
- `kills`/`deaths` confirmadas do personagem ativo, deduplicadas; `loot` é valor estimado de saques pessoais (prata); `profit` é o saldo de ordens concluídas da sessão (não lucro realizado por custo do estoque). Não somar loot e saldo comercial. Valores desconhecidos são `null`, nunca zero inventado.
- Sessão de contagem local com reset manual e troca de personagem sem mistura; hooks no cliente, sem duplicar captação, não bloquear thread de captura. A BTV só retransmite o vídeo composto.
- Não expor nome de jogador, saldo, item de compra privada, destinatário, transação, token ou dados de conta no JSON.


## Integração piloto no Combat Client
Na aba GUILD, clique INICIAR PLACAR OBS. Se quiser mostrar o saldo comercial, marque a opção antes de iniciar. Copie a URL e adicione uma fonte Navegador à cena WAR ROOM LIVE no OBS **do mesmo PC**. URL loopback estável, chave local privada; não use na página pública ou em outro PC. O relay BTV continua recebendo apenas vídeo.

O produtor local informa abates/mortes letais observados do personagem atual e saques próprios de itens (valor unitário estimado × quantidade, exclui prata/lixo). O campo `profit` da versão 1 representa **saldo estimado de ordens concluídas** na sessão, baseado no NetProfit do monitor original e taxa de distância: receitas – compras – taxas estimadas, somente correios de confirmação com data na sessão. Não é lucro realizado pelo custo do estoque. Compras/vendas instantâneas originadas em requests, ordens expiradas e correios antigos não entram nesse saldo; sem confirmação o painel mostra "—". Histórico original permanece local. A inferência de custos por lote/qualidade e confirmação de transações instantâneas ainda requerem homologação. A fonte fica desligada até ação explícita; reset da sessão/ troca de personagem ou região não combina contadores. A chave fica em obs-overlay-key.txt no AppData local; não compartilhe a URL.


## Encaixe do painel integrado — cena Gameplay (1080p)

O tamanho da fonte determina a composição, sem alterar a URL local:
- **Painel completo recomendado:** 1470 × 280, posição aproximada X=450, Y=800 na tela base de 1920 × 1080. O painel tem o título WAR ROOM LIVE integrado e duas linhas de indicadores. Deve cobrir somente a arte fixa à direita da webcam, sem ocultar a webcam, o jogo, a proteção do minimapa ou a fonte de alertas PIX.
- **Faixa compacta:** fonte com altura inferior a 240 px, por exemplo a existente de 1920 × 110. Exibe os indicadores em uma única faixa, sem repetir o título da arte fixa.

Faça uma cópia da coleção de cenas antes de alterar a fonte. Na cena Gameplay, abra as propriedades da fonte Navegador do placar, altere largura/altura, depois use Transformar → Editar transformação para ajustar a posição e restaurar a escala 1:1 se necessário. Mantenha a fonte de alertas PIX acima do painel e não mude a configuração do QR. Os valores e permissões da API continuam idênticos: nenhuma estimativa é transformada em gasto realizado, e métricas desativadas não ocupam espaço. Verifique em prévia ou gravação local antes de iniciar a transmissão.
