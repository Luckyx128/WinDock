# WinDock: roadmap

Fila de features aprovada pelo usuário em 15/12/2026. Faça os itens em ordem, um de cada vez. Ao terminar um item, marque-o como feito aqui, com o hash do commit.

Regras para todos os itens:
- Siga o AGENTS.md, os tokens de design e os ícones Lucide. Confira o visual com `--render-snapshots`.
- Faça commits pequenos, sem push, terminando com `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Aplique na dock em uso só se não houver jogo em tela cheia. Se houver, espere e avise.
- O usuário tem um limite de uso: seja econômico e não faça explorações longas.
- Ao fim de cada item, reporte com `maestri ask "Claude Code @ Lookin" "<resumo curto em português + print>"` e siga para o próximo.
- Se um item exigir uma dependência pesada, um serviço externo ou uma decisão de gosto importante, pergunte antes por esse mesmo canal.

## Fila

1. [x] **Prateleira (shelf), como o Yoink/Dropover do Mac.** Feito em `3332e99`. É uma área temporária onde se solta arquivos, textos ou imagens arrastados de qualquer janela e de onde se arrasta de volta para qualquer outra tela ou app. Ela aparece como um painel flutuante quando um arraste chega perto da borda ou da dock, e também como um item fixo na dock. Os itens ficam guardados até serem retirados: arrastar para fora move ou copia, e há botões para limpar e para abrir no Explorador. Funciona com vários monitores.
2. [x] **Soltar arquivo num ícone da dock:** Feito em `b6202bf`. soltar no Chrome abre o arquivo nele; soltar numa pasta move o arquivo (com Ctrl, copia). Mostre um destaque no ícone durante o arraste.
3. [x] **Modo jogo automático:** Feito em `dc7657a`. com um app em tela cheia exclusiva ou sem borda (jogo), pausa as animações, os widgets e as consultas em segundo plano, e esconde as notificações da dock. Tudo volta ao sair do jogo. Opção nas Configurações.
4. [x] **Pilhas de pastas:** Feito em `d252904`. um clique em Downloads (ou em outra pasta fixada) abre um leque ou uma grade com os arquivos recentes. Dá para arrastar os arquivos para fora e há o botão "Abrir no Explorador".
5. [x] **Prévia ao passar o mouse com ações de mídia:** Feito em `8d96189`. controles de tocar, pausar e avançar, pelo GlobalSystemMediaTransportControls, para apps com mídia (Spotify, navegador com YouTube). No Discord, um botão de mutar, se houver um jeito confiável.
6. [-] **Widget do Maestri e avisos de agente:** Pulado: o Maestri não tem uma fonte estável do estado dos agentes fora dos terminais conectados (a CLI só funciona dentro do canvas e `~/.maestri` guarda estado interno, versionado e sem documentação). Retomar se o Maestri publicar uma API ou eventos. primeiro descubra se há uma forma estável de ler o estado dos agentes (o CLI `maestri`, arquivos locais em `~/.maestri`). Se houver, crie um widget com os agentes trabalhando, aguardando ou terminados, e um selo no ícone do Maestri quando algum precisar de resposta. Se não houver, registre aqui e pule o item.
7. [x] **Visualizador de música:** Feito em `c866373` (medidor de pico do Windows em vez de captura de loopback: mais leve, sem dependência). um widget e/ou um efeito no meio-tom que pulsa com o áudio do sistema (captura de loopback via WASAPI). Precisa ser leve e pausar no silêncio.
8. [x] **Modo ASCII no widget decorativo:** Feito em `a01adf7`. a imagem desenhada com caracteres, como alternativa aos pontos.
9. [x] **Tema automático:** Feito em `7c9abe6` (tema da noite entre temas escuros: ainda não há tema claro). a cor de destaque segue a cor dominante do papel de parede (opcional) e há troca de dia e de noite.
10. [x] **Animações:** Feito em `3f75eef`. os ícones quicam ao abrir um app, há transição suave ao reordenar e ao fixar ou desafixar. Respeite a opção do Windows de reduzir animações.
11. [x] **Busca rápida:** Feito em `eb7d50d` (Alt+Espaço, ou Ctrl+Alt+Espaço se ocupado; liberado em tela cheia). um atalho global abre uma barra que busca apps, arquivos recentes e opções das Configurações.
12. [x] **Biblioteca de jogos unificada:** Feito em `7726cb1` e `099d998` (a Epic nova, instalada por usuário, fica em `%LOCALAPPDATA%\com.epicgames.eglv2`; testada com o jogo real). Xbox e Epic além da Steam, na vitrine.
13. [x] **Widget de desempenho em jogo:** Feito em `9079e30` (temperatura e uso da GPU, memória de vídeo e uso da CPU, sem nada extra; painel em jogo opcional, desligado por padrão. Sem temperatura da CPU: exigiria driver. FPS em `35e9833` com o PresentMon da Intel, que exige o grupo "Usuários de log de desempenho": botão "Permitir FPS" nas configurações). temperatura e uso de GPU e CPU (e FPS, se houver um caminho viável sem driver extra). Investigue antes e pergunte sobre as dependências.
14. [x] **Bastidores:** Feito em `f83650e`, `5544040` e `a935bc7` (testes em `tests/WinDock.Tests`: `dotnet test -c Release`; publicação: `tools/publish.ps1` gera `dist/WinDock-<versão>-win-x64.zip` + `.sha256`, e `tools/install.ps1` instala por usuário; a atualização procura a última release `vX.Y.Z` com esse zip. Release v6.0.0 aprovada). um projeto de testes básico para os serviços (ícones, uso de IA, meio-tom), um instalador ou script de publicação e a atualização automática a partir das releases do GitHub (pergunte antes de criar releases).
9b. [x] **Tema claro (dia):** Feito em `9405eb6`. um tema claro no estilo Grafite (superfícies off-white/cinza muito claro, contornos finos, destaque azul com contraste AA), com tokens próprios. Conferir todas as telas com `--render-snapshots` (dock sólida e transparente, widgets, grade, Configurações, menus, prateleira, pilhas, prévias), porque cores fixas e textos brancos vão aparecer. Nitidez: ClearType no fundo claro da barra sólida; na barra transparente o texto precisa continuar legível sobre o papel de parede. O "Tema da noite" passa a ser dia = claro e noite = escuro (padrões ajustados, opções continuam desligadas).

## Ideias novas
(O orquestrador acrescenta ideias aqui.)
