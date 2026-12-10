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
- **🧭 Submenu Nativo "CO-OP ONLINE" no Menu Principal (`CoopMainMenuUi`):**
  - Integrado diretamente no Menu Principal do Cuphead (`SlotSelectScreen`) com navegação completa por **Controle, Teclado e Mouse**.
  - Crie sua sala Steam, convide amigos, entre com código copiado ou entre com 1 clique pela lista **Amigos Jogando Agora** (`SteamFriends.GetFriendGamePlayed`), sem precisar nem abrir o painel `F9`!
  - O painel técnico **`F9`** começa recolhido por padrão (`auto_open_overlay = false`) e abre a qualquer momento para Ressincronizar, ver Ping, Copiar Log, Direct UDP/LAN e Desconectar.
- **🧬 Motor Harmony 2.2.2 Opcional (`CoopHarmonyBridge` + `CoopBossRng`):**
  - Isola a aleatoriedade dos chefes em um gerador determinístico dedicado (`CoopBossRng`) via transpiler sob demanda por chefe + hooks em `Rand`, `MinMax`, `PlayerManager.GetNext`/`GetRandom`, `DamageReceiver.Awake`/`TakeDamage`, `AbstractPlatformingLevelEnemy.OnParry` e `SceneLoader.Load*`.
  - Sons, partículas e faíscas cosméticas nunca mais desviam o RNG dos chefes, e inimigos/parries/transições são capturados no frame 0 (0ms de janela cega).
  - **100% Opcional:** Defina `use_harmony = false` no `doorstop_config.ini` (ou apague `0Harmony.dll`) para rodar no modo Doorstop Puro (o `0Harmony.dll` nem sequer é carregado na memória).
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
- **🧹 Limpo e 100% Reversível (Sem `.exe`, Sem Instalador, Sem BepInEx):**
  - Carregado via Unity Doorstop + `0Harmony.dll` opcional. **Nunca altera nem substitui os arquivos originais do seu Cuphead**.
  - Desinstalação simples e limpa: basta apagar os arquivos do mod para voltar ao jogo 100% vanilla a qualquer momento.

---

## 📥 Como Instalar

> **Observação:** Você e seu amigo precisam ter o jogo Cuphead original na Steam.

1. Baixe o arquivo `CupheadCoop-v2.0.0.zip` na página de [Releases](https://github.com/SHAIDERWOW/CupHeadCoop/releases) (ou no [Nexus Mods](https://www.nexusmods.com/cuphead/mods/219)).
2. Extraia o conteúdo do arquivo `.zip` diretamente dentro da pasta de instalação do seu Cuphead:
   - Caminho padrão da Steam: `C:\Program Files (x86)\Steam\steamapps\common\Cuphead\`
3. Verifique se os arquivos abaixo estão na pasta junto com o `Cuphead.exe`:
   - `winhttp.dll`
   - `doorstop_config.ini`
   - `CupheadCoop.dll`
   - `0Harmony.dll` *(opcional: ativa o submenu nativo no Menu Principal e a sincronização avançada de chefes; pode ser desligado via `use_harmony = false`)*
4. Inicie o Cuphead normalmente pela Steam!

---

## 🕹️ Como Jogar Online

1. Abra o Cuphead na Steam (ambos os jogadores).
2. No **Menu Principal** do Cuphead, selecione **`CO-OP ONLINE`** (navegável por Controle, Teclado ou Mouse) ou pressione **`F9`** a qualquer momento para abrir o painel técnico.

### Opção A: Sala de Amigos da Steam (Recomendado - Mais Fácil)
- **Host (Quem vai hospedar):** Selecione **"Criar Sala Steam (Host)"** no submenu `CO-OP ONLINE` do Menu Principal (ou aperte **`F5`** no painel `F9`), depois convide seu amigo na Steam ou copie o código da sala.
- **Client (Quem vai entrar):** Escolha seu amigo direto em **"Amigos Jogando Agora"** no submenu `CO-OP ONLINE`, aceite o convite na Steam ou entre com o código copiado (**`F6`** no `F9`).
- **Pronto!** Carregue qualquer slot de save. O Jogador 2 entrará automaticamente no jogo como Mugman ou Ms. Chalice!

### Opção B: Direto por UDP (Rede Local / Offline)
- Abra o painel técnico (**`F9`**), escolha uma porta (padrão: `26891`) e clique em **Host UDP** / **Join UDP**.

---

## 🗑️ Como Desinstalar (Voltar ao Jogo Original)

Se você ou seu amigo quiserem remover o mod:
1. Abra a pasta do seu Cuphead e delete os arquivos do mod:
   - `winhttp.dll`
   - `doorstop_config.ini`
   - `CupheadCoop.dll`
   - `0Harmony.dll`
2. Pronto! O jogo voltará a ser 100% original sem alterar seus saves nem a DLC.

---

## ⌨️ Teclas de Atalho e Configurações (`doorstop_config.ini`)

| Tecla Padrão | Opção no INI | Ação |
| :---: | :--- | :--- |
| **`F9`** | `overlay_key` | Abre/fecha o Painel Técnico do Mod e o cursor do mouse |
| **`F5`** | `host_key` | Cria a Sala Steam (se desconectado) / Abre convite da Steam (se for Host) |
| **`F6`** | `join_key` | Cola o código da sala e entra / Copia o código da sala atual (se for Host) |

Todas as configurações ficam na seção `[CupheadCoop]` do `doorstop_config.ini`:

| Chave | Padrão | Descrição |
| :--- | :---: | :--- |
| `use_harmony` | `true` | Liga/desliga o módulo opcional `0Harmony.dll` (`false` = modo Doorstop Puro sem carregar a DLL) |
| `enable_main_menu_coop` | `true` | Adiciona o submenu nativo `CO-OP ONLINE` ao Menu Principal do Cuphead |
| `auto_open_overlay` | `false` | Abre o painel `F9` ao iniciar o jogo (fallback automático para `true` se o Menu Principal estiver desativado) |
| `auto_hide_overlay_in_level` | `true` | Fecha o painel `F9` automaticamente ao entrar em uma fase |
| `auto_check_updates` | `true` | Verifica silenciosamente se há novas versões no GitHub ao iniciar |
| `language` | `auto` | Idioma da interface: `auto` (segue os 12 idiomas do Cuphead) ou `pt`, `en`, `fr`, `it`, `de`, `es`, `es-la`, `ko`, `ru`, `pl`, `ja`, `zh` |
| `overlay_key` / `host_key` / `join_key` | `F9` / `F5` / `F6` | Teclas de atalho configuráveis (nomes `KeyCode` do Unity) |
| `show_ping_hud` | `false` | Exibe um mini contador discreto `Ping: XX ms` no canto superior quando conectado |
| `default_udp_port` | `26891` | Porta padrão para Direct UDP / LAN (`1024..65535`) |
| `last_udp_ip` | `127.0.0.1` | IP padrão para Direct UDP / LAN (somente leitura do INI) |
| `auto_reconnect_attempts` | `3` | Número de tentativas automáticas de reconexão Steam P2P (`0..10`) |
| `steam_rich_presence` | `true` | Exibe o chefe/ilha atual no status de amigos da Steam |
| `enable_debug_logs` | `false` | Grava diagnósticos detalhados de Harmony e sync no `CupheadCoop.log` |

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
- Patching opcional em tempo de execução via [Harmony 2.2.2](https://github.com/pardeike/Harmony) (Licença MIT, por Andreas Pardeike).
- Cuphead é uma marca registrada da **Studio MDHR Entertainment Inc.** Este é um projeto de código aberto independente, sem qualquer afiliação oficial com a Studio MDHR.
