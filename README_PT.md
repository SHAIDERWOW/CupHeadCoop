# CupheadCoop - Mod de Co-op Online Nativo + Sincronização de Conquistas Steam

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/Plataforma-Steam%20(PC)-orange.svg)](https://store.steampowered.com/app/268910/Cuphead/)
[![Versão do Jogo](https://img.shields.io/badge/Cuphead-v1.3.4%20%2B%20DLC-brightgreen.svg)]()
[![Releases](https://img.shields.io/github/v/release/SHAIDERWOW/CupHeadCoop?color=red)](https://github.com/SHAIDERWOW/CupHeadCoop/releases)

**Português (Brasil)** | [**English**](README.md)

> **Mod de multiplayer online nativo e 100% clean-room para Cuphead (versão Steam).**  
> Jogue a campanha principal completa e a DLC *The Delicious Last Course* com um amigo pela internet sem o atraso do Steam Remote Play Together, sem necessidade de Hamachi ou Radmin, e com **conquistas da Steam e progresso do save sincronizados para AMBOS os jogadores**!

---

## 🎮 Funcionalidades Principais

- **🏆 Sincronização Completa de Conquistas Steam (`CoopOnlineInterface`):**
  - Todas as 42 Conquistas Steam (jogo base + DLC) desbloqueiam para o **Host e para o Cliente** em tempo real.
  - Venceu um chefe jogando de Ms. Chalice, comprou itens no Empório do Porkrind ou derrotou chefes secretos? As conquistas sobem na hora na conta Steam dos dois jogadores!
- **⚡ Zero Atraso de Input (Controle 100% Local):**
  - Diferente do Steam Remote Play Together (que transmite vídeo comprimido com lag nos botões), os dois jogadores rodam o Cuphead localmente no próprio PC. Seus pulos, parries, dashes e tiros respondem na hora (0ms de atraso).
- **🌐 Steam P2P Integrado (Sem Redirecionar Portas / Sem VPN):**
  - Conecte-se facilmente através da sua lista de amigos da Steam ou compartilhando um Código de Sala com atalhos de teclado (`F5` / `F6`). Sem Hamachi, sem Radmin e sem abrir portas no roteador.
  - Também inclui modo Direto por UDP para quem preferir jogar em LAN / rede local offline.
- **🌐 Regionalização Dinâmica (PT-BR / EN) e Verificador de Atualizações:**
  - Segue automaticamente o idioma configurado no seu Cuphead (Português do Brasil ou Inglês) em todos os textos e mensagens, com botão de troca manual no menu `F9`.
  - **Lista de Jogadores na Sessão com Ping e Feedback Instantâneo:** Exibe o nome da Steam, função (`[Host]` / `[Player 2]`) e o ping em tempo real (`ms`) no menu `F9`, além de botões com confirmação instantânea para **Copiar Código (`✔ Código Copiado!`)** e **Copiar Log (`✔ Log Copiado!`)**, e atalhos padronizados **GitHub (Feedback & Bugs)** e **Nexus Mods (Feedback & Bugs)**.
  - Verificação silenciosa e assíncrona ao iniciar o jogo avisa se houver uma nova versão com botões diretos para **[Baixar no GitHub]** e **[Baixar no Nexus Mods]**.
- **🔄 Sincronização Completa da Gameplay:**
  - **Portão de Início de Fase Sincronizado (`LevelReadyGate`):** Barreira estrita em 2 fases vinculada à sequência da cena que congela `CupheadTime` e `Time.timeScale` até os dois PCs terminarem o loading, sincronizando as tabelas de padrões de ataque uma única vez antes do frame 0 para que `"Ready? WALLOP!"` comece junto e sem loops de pacotes na rede.
  - **Botão de Ressincronização Completa da Partida (`F9`):** Clicar em **"Ressincronizar Partida / Forcar Player 2"** (`✔ Partida Ressincronizada!`) tanto no Host quanto no Cliente ressincroniza imediatamente a cena atual, progresso no Mapa, posição/sub-HP/fase do chefe, inimigos ativos e estado dos jogadores.
  - **Menu de Pause Visual Compartilhado (`PauseSync`):** Pausar ou despausar durante a fase ou no Mapa-Múndi abre e fecha o menu de pause visualmente nos dois computadores ao mesmo tempo.
  - **Seleção de Fase e Dificuldade no Mapa (`MapLevelSelectSync`):** Quando qualquer jogador interage com uma fase no Mapa-Múndi, ambos veem a placa com o nome do chefe e o cursor de dificuldade (`Simple` / `Regular` / `Expert`) se movendo ao vivo (sem piscar a tela ao cancelar).
  - **Menu de Equipamentos no Mapa (`EquipMenuSync`):** Abrir o menu de armas e habilidades abre para ambos os jogadores, exibe os itens equipados pelo Jogador 2, espelha rotações de carta e cursores em tempo real, aguarda os dois confirmarem para fechar e atualiza o barco da DLC pós-Mausoléu.
  - **Loja do Porkrind com Carteiras Independentes e Saída Sincronizada (`ShopStateSync` & `ShopPurchase`):** Igual ao Cuphead original, Jogador 1 e Jogador 2 mantêm carteiras de moedas e compras separadas (enquanto moedas coletadas continuam indo para os dois), com sincronização transacional de compras, animação na prateleira e espera mútua para sair.
  - **Diálogos de NPCs no Mapa e em Fases (`MapDialogueSync` & `DialogueSync`):** Sincroniza conversas com NPCs no Mapa-Múndi (`MapDialogueInteraction`, `SpeechBubble`, escolhas, Barbershop, notificações e todas as 8 transições `Cutscene.Load` como o Barqueiro da DLC) e diálogos internos (Elder Kettle, Padaria do Saltbaker, Mausoléu, Torre do Rei), com travas contra conflito de menus e recuperação anti-softlock automática.
  - **Mapa-Múndi Anti-Clipping e Limite Suave de Câmera:** Isola a física do boneco remoto no mapa (`Kinematic` + `Trigger`) e ativa colisão contínua no jogador local, substitui as bordas sólidas invisíveis da câmera no online por um freio suave apenas na velocidade de afastamento, posiciona retornos com checagem de paredes e sincroniza o atalho secreto da DLC.
  - **Mausoléu Sincronizado (`MausoleumGhostSync`):** Fantasmas sincronizados pelo Host, parries espelhados entre os dois jogadores, cutscene de vitória da Ms. Chalice sincronizada no Cliente e proteção contra "Game Over" falso.
  - **Sincronização de Inimigos em Run & Gun, Avião e Chefes (`EnemySync` & `SpawnerTriggerSync`):** Sincroniza gatilhos de spawners, posições, vida, mortes e dano em inimigos Run & Gun e invocações destruíveis (como as cenourinhas do Botânico Rebelde), com cache otimizado de entidades no Guest, proteção de inimigos fixos/em trilho e interpolação por frame com velocidade predita (`InterpolateRemoteEntitiesSmoothly`) para rolagem de câmera fluida e sem engasgos no Run & Gun.
  - **Comandos Bidirecionais (`SceneRequestSync`):** Qualquer um dos dois jogadores (Host ou Player 2) pode dar *Retry/Restart* (com filtro contra o bug do "espírito invisível"), voltar ao Mapa ou iniciar fases pelo Mapa-Múndi. Voltar ao Menu Principal ou sair da sala zera movimentos residuais e fecha o lobby de forma limpa.
  - **Espelhamento do Mapa-Múndi em Memória RAM (`WorldSaveMirror`):** Sincroniza pontes abertas, bandeiras de chefes vencidos e diálogos de NPCs (`Dialoguer`) do Host na memória RAM do Cliente, **sem sobrescrever o arquivo de save pessoal do Cliente no HD**.
  - **Dano Universal Independente e Sincronização de Padrões de Chefes (`EntityDamageSync`, `BossEntitySync` & `BossPatternSync`):** Tanto o Jogador 1 quanto o Jogador 2 causam 100% do próprio dano real sem lag na sua tela (mesmo se o parceiro morrer ou ficar AFK), agrupado em um canal dedicado Steam P2P de baixa latência (Canal 2) em todos os alvos com `DamageReceiver` (incluindo chefes multi-hitbox com `CollisionChild`, sub-chefes, Run & Gun e Avião), junto com replicação de sub-HP, mortes confiáveis, avanço exato fase a fase, tabelas de padrões normalizadas em todos os chefes e sincronização profunda para chefes multifase da Ilha 2 (`BaronessLevel` Sugarland Shimmy e `ClownLevel` Carnival Kerfuffle).
  - **Chefes, Propriedades e Trava de Knockout:** Vida real do chefe (`AbstractLevelProperties`), linha do tempo, mudanças de fase, semente aleatória (RNG) e anúncio de `KNOCKOUT!` (`LevelOutcomeSync`) 100% sincronizados.
  - **Fases Run & Gun:** Moedas (`LevelCoin`) coletadas por qualquer um dos jogadores são computadas para ambos (`5/5`).
  - **Cassino do Rei Dado:** Posição no tabuleiro, casas com corações extras (`HEART_INDEXES`) e o resultado do parry no dado (`DicePalaceMainLevelDice`) sincronizados com precisão.
  - **Mecânicas de Reviver:** Tanto o parry no coração rosa do fantasma (`OnParrySwitch`) quanto o roubo de 1 HP do parceiro no topo da tela (`ReviveOutOfFrame`) funcionam perfeitamente no online.
  - **Fases de Avião (Shmup):** Disparos, bombas, ataques EX, Supers, parries e o estado de encolher em mini-avião (`Shrink_In` / `Shrink_Out`) totalmente sincronizados.
  - **Troca de Equipamentos em Tempo Real:** Trocar de armas ou amuletos (ex.: Biscoito Astral da Ms. Chalice, Smoke Bomb, Relíquia Amaldiçoada) no Mapa ou na tela de Game Over atualiza imediatamente para o outro jogador.
- **🛡️ Proteções Anti-Softlock, DLC e Conexão:**
  - **Verificação de DLC e Versão no Handshake:** Detecta automaticamente se ambos têm a DLC *The Delicious Last Course* e a mesma versão do mod, bloqueando carregamentos inválidos para **evitar tela de loading infinita** caso um jogador não tenha a DLC.
  - **Convite com Jogo Fechado (`+connect_lobby`) e Reconexão Automática:** Aceita convites da Steam mesmo com o jogo fechado (aguardando os saves carregarem antes de conectar) e tenta reconectar sozinho até 3 vezes se a conexão oscilar.
  - Corrige travamentos nativos do jogo ao fechar a tela de equipamentos (`MapEquipUI`) ou ao sair da loja do Porkrind (`ShopScene`).
  - Bloqueia cliques acidentais na opção "Remover Jogador 2" no menu de Pause durante a partida online.
- **🧹 Limpo e 100% Reversível:**
  - Carregado via Unity Doorstop. **Nunca altera nem substitui os arquivos originais do seu Cuphead**.
  - Desinstalação simples e limpa: basta apagar os 3 arquivos do mod para voltar ao jogo 100% vanilla a qualquer momento.

---

## 📥 Como Instalar

> **Observação:** Você e seu amigo precisam ter o jogo Cuphead original na Steam.

1. Baixe o arquivo `CupheadCoop-v1.3.8.zip` na página de [Releases](https://github.com/SHAIDERWOW/CupHeadCoop/releases) (ou no [Nexus Mods](https://www.nexusmods.com/cuphead/mods/219)).
2. Extraia o conteúdo do arquivo `.zip` diretamente dentro da pasta de instalação do seu Cuphead:
   - Caminho padrão da Steam: `C:\Program Files (x86)\Steam\steamapps\common\Cuphead\`
3. Verifique se os arquivos abaixo estão na pasta junto com o `Cuphead.exe`:
   - `winhttp.dll`
   - `doorstop_config.ini`
   - `CupheadCoop.dll`
4. Inicie o Cuphead normalmente pela Steam!

---

## 🕹️ Como Jogar Online

1. Abra o Cuphead na Steam (ambos os jogadores).
2. Pressione **`F9`** na Tela de Título ou no Mapa para abrir o menu do **CupheadCoop**:
   - O menu mostra o status da Steam API, ping, seu papel (Host/Client) e as opções de sala.

### Opção A: Sala de Amigos da Steam (Recomendado - Mais Fácil)
- **Host (Quem vai hospedar):** Pressione **`F5`** (ou clique em **"1. CRIAR SALA STEAM - Host"**). Em seguida, pressione **`F6`** para copiar o código da sala e mande para seu amigo (ou clique em **"Convidar na Steam"** para abrir o menu de amigos da Steam).
- **Client (Quem vai entrar):** Copie o código de sala que o Host lhe enviou, pressione **`F6`** (ou clique em **"Colar+Entrar"**) dentro do menu `F9`.
- **Pronto!** Carregue qualquer slot de save. O Jogador 2 entrará automaticamente no jogo como Mugman ou Ms. Chalice!

### Opção B: Direto por UDP (Rede Local / Offline)
- O Host escolhe uma porta (padrão: `26891`) e clica em **Host UDP**.
- O Client digita o IP local do Host e clica em **Join UDP**.

---

## 🗑️ Como Desinstalar (Voltar ao Jogo Original)

Se você ou seu amigo quiserem remover o mod:
1. Abra a pasta do seu Cuphead e simplesmente delete os 3 arquivos do mod:
   - `winhttp.dll`
   - `doorstop_config.ini`
   - `CupheadCoop.dll`
2. Pronto! O jogo voltará a ser 100% original sem alterar seus saves nem a DLC.

---

## ⌨️ Teclas de Atalho

| Tecla | Ação |
| :---: | :--- |
| **`F9`** | Abre/fecha o Menu do Mod e o cursor do mouse |
| **`F5`** | Cria a Sala Steam (se estiver desconectado) / Abre o convite de amigos da Steam (se for Host) |
| **`F6`** | Cola o código da sala da área de transferência e entra / Copia o código da sala atual (se for Host) |

### Configuração Opcional (`doorstop_config.ini`)
Você pode personalizar o comportamento ao iniciar o jogo na seção `[CupheadCoop]` do `doorstop_config.ini`:
- `auto_open_overlay = true` (mude para `false` para iniciar sem abrir o menu automaticamente; ainda abre a qualquer momento com **`F9`**)
- `auto_check_updates = true` (mude para `false` para desativar a verificação automática de atualizações ao abrir o jogo)

---

## 🐛 Como Reportar Bugs e Diagnósticos

Se você encontrar algum bug raro ou dessincronia durante uma luta de chefe:
1. Localize o arquivo `CupheadCoop.log` dentro da pasta onde o Cuphead está instalado logo após a partida.
2. Peça para o seu amigo que jogou junto pegar também o `CupheadCoop.log` dele.
3. Abra uma issue no [GitHub Issues](https://github.com/SHAIDERWOW/CupHeadCoop/issues) e anexe ambos os arquivos de log.

---

## 🧪 Testes Automatizados de Validação (QA)

O projeto conta com uma suíte de testes automatizados ([`tests/run_automated_qa.py`](tests/run_automated_qa.py)) que inicializa uma instância isolada do jogo em sandbox e valida 7 etapas fundamentais de rede:
1. Inicialização do Doorstop e comunicação com a ponte RPC interna
2. Handshake de rede e ativação do modo multiplayer para 2 jogadores
3. Interceptação local de conquista Steam
4. Sincronização remota da conquista no outro jogador
5. Spawn dos dois jogadores na cena do chefe (`scene_level_veggies`)
6. Sincronização contínua de posição e tiro em tempo real
7. Verificação de subsistemas críticos (anti-softlocks, troca de armas, espelhamento de loja e pacotes do Rei Dado)

Para rodar os testes:
```powershell
python tests/run_automated_qa.py
```

---

## 📜 Licença e Avisos

- Distribuído sob a licença [MIT License](LICENSE).
- Utiliza o carregador [Unity Doorstop](https://github.com/NeighbourhoodRevival/UnityDoorstop).
- Cuphead é uma marca registrada da **Studio MDHR Entertainment Inc.** Este é um projeto de código aberto independente, sem qualquer afiliação oficial com a Studio MDHR.
