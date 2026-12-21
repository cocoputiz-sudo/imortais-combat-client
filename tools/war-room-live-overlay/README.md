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


## Integração piloto no Combat Client
Na aba GUILD, clique INICIAR PLACAR OBS. Se quiser mostrar o saldo comercial, marque a opção antes de iniciar. Copie a URL e adicione uma fonte Navegador 1920x110 à cena WAR ROOM LIVE no OBS **do mesmo PC**. URL loopback estável, chave local privada; não use na página pública ou em outro PC. O relay BTV continua recebendo apenas vídeo.

O produtor local informa abates/mortes letais observados do personagem atual e saques próprios de itens (valor unitário estimado × quantidade, exclui prata/lixo). O campo `profit` da versão 1 agora representa **saldo estimado de ordens concluídas** na sessão, baseado no NetProfit do monitor original e taxa de distância: receitas – compras – taxas estimadas, somente correios de confirmação com data na sessão. Não é lucro realizado pelo custo do estoque. Compras/vendas instantâneas originadas em requests, ordens expiradas e correios antigos não entram nesse saldo; sem confirmação o painel mostra "—". Histórico original permanece local. A inferência de custos por lote/qualidade e confirmação de transações instantâneas ainda requerem homologação. A fonte fica desligada até ação explícita; reset da sessão/ troca de personagem ou região não combina contadores. A chave fica em obs-overlay-key.txt no AppData local; não compartilhe a URL.


## Sons e replay (opt-in, futuro v0.7.11)
O HTML do placar permanece igual à v0.7.10. Marque **Sons de abates e mortes** antes de iniciar o placar. Na fonte Navegador já existente do OBS, habilite **Controlar áudio pelo OBS** e ajuste o volume no mixer. Use **TESTAR SOM OBS** após identificar o personagem (não soma abates nem mortes). As sequências de abates em até 12s têm tons originais distintos; eventos rápidos são coalescidos no navegador. Não há alertas antigos ao recarregar ou reconectar.
Para replay, habilite a gravação de Highlights e autosave de abates, marque **Replay automático** e inicie o placar. Copie a URL de replay para uma nova fonte Navegador 640×360 transparente e posicione-a longe do minimapa e dos comandos. Não altere a fonte de placar nem a arte. O clipe aparece só quando um novo highlight de abate pessoal é finalizado (normalmente depois do pós-roll): até 6s antes e 4s depois do primeiro evento, a partir de seu offset real no arquivo. No máximo um replay a cada 30s; os anteriores não são repetidos. Não cria outro gravador nem copia o vídeo. O arquivo é servido apenas no loopback por identificador temporário, por streaming de intervalos, sem nome/caminho público.
O replay só exibe o recorte central de 55% do vídeo e é mudo. Isso exclui a borda padrão do HUD, **mas deve ser conferido em gravação local com o seu HUD antes de transmitir**: um minimapa, chat ou dado sensível reposicionado no centro pode ficar visível. O clipe fica oculto se a origem falhar, o decoder não suportar o vídeo ou os dados estiverem expirados. Configure o replay apenas uma vez, como fonte separada, e o deixe desligado se não quiser exibi-lo. Não há troca automática de cena ou transmissão.


## Fama por abate e teste de som (v0.7.12)
Marque **Mostrar a fama por abate da sessão** antes de iniciar o placar para exibir a coluna FAMA. O valor vem do War Room pareado (oficial ou estimado pelo IP da vítima), consultado a cada 10 s pelo client; a página do OBS continua sem acesso à rede além do loopback. **TESTAR SOM OBS** funciona com o jogo fechado e não altera o placar; para ouvir no fone, use Monitorar e enviar no OBS.
