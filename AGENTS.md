# Diretrizes Arquiteturais do Projeto WinDock

Ao desenvolver e manter os módulos de Shell, AppBar, Interface e Serviços do WinDock, todos os agentes e desenvolvedores devem seguir estritamente as regras abaixo:

## 1. Arquitetura de Shell e AppBar (Win32 & WPF)
- **Nunca use `Visibility = Visibility.Collapsed` para Tela Cheia**:
  - A janela da `TaskbarWindow` registra uma reserva de área de trabalho no sistema operacional via `SHAppBarMessage(ABM_SETPOS)`. Colapsar o `Visibility` da janela cancela essa reserva, permitindo que aplicativos maximizados ou borderless (ex: Arc / Dia Browser) expandam sobre a área da dock e gerem falso-positivo eterno de tela cheia.
  - Para alternar tela cheia (jogos, vídeos F11), manipule **exclusivamente o Z-Order**:
    - Tela cheia ativa: `Topmost = false` e `Win32Interop.SetWindowPos(hwnd, Win32Interop.HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE)`.
    - Retorno da tela cheia: `Topmost = true`, `Win32Interop.SetWindowPos(hwnd, Win32Interop.HWND_TOPMOST, ...)` e chamada a `RegisterOrUpdateBar()`.
- **Checagem de Ciclo de Vida WPF**:
  - Durante os eventos `OnSourceInitialized` e `OnLoaded`, a propriedade `UIElement.IsVisible` é `false` até a conclusão do primeiro passe do compositor DWM.
  - Nunca utilize `!window.IsVisible` para decidir chamar `ShowWindow(hwnd, SW_HIDE)`. Use sempre `window.Visibility != Visibility.Visible`.
- **Filtro de Tela Cheia no WindowTracker**:
  - Janelas com `WS_CAPTION`, estado maximizado (`IsZoomed` ou `WS_MAXIMIZE`), ou pertencentes ao processo do WinDock NUNCA devem ser consideradas tela cheia.

## 2. Padrões de Renderização XAML (Layout & Hover)
- **Prevenção de Clipping no Hover**:
  - Sempre defina `ClipToBounds="False"` em botões e slots que utilizam animações de escala (`RenderTransform` com `ScaleTransform`).
  - Containers de layout pais (como `ScrollViewer` e `StackPanel` da Dock) devem ter `ClipToBounds="False"` e margens/paddings verticais suficientes (mínimo `Padding="4,0"` e `Margin="6,0"`).
  - Em estados de hover com bordas de destaque, use `BorderThickness="1.5"` ou superior para garantir renderização nítida e contínua sem quebras provocadas por subpixel antialiasing.
- **Tipografia: o modo de texto depende de escala e transparência (Todas as Janelas e Widgets)**:
  - **Texto sob escala fracionária** (a faixa da dock dentro da `TaskbarWindow`, escalada por `DockScale` via `LayoutTransform`, ex. 65/48 = 1.354 ou 44/48 = 0.917): nunca deixe o texto ser escalado pela transformação. Em `Display` ele é esticado como bitmap; em `Ideal` fica mole e o WPF desliga o ClearType sob a escala (ambos medidos em teste). Use `controls:CrispTextScale.Scale="{Binding DockScale}"` no container escalado: cada TextBlock recebe `FontSize × escala` e o transform inverso, então é desenhado no tamanho real em pixels, em `Display` + ClearType. Ícones bitmap e vetores continuam escalados normalmente. O tamanho de fonte dentro da faixa deve ser estático (sem triggers/bindings mudando `FontSize`).
  - **Janelas opacas sem escala** (`AllowsTransparency="False"`: `CustomizationWindow`, `WindowPreviewFlyout`): use `TextFormattingMode="Display"`, `TextRenderingMode="ClearType"` e `RenderOptions.ClearTypeHint="Enabled"`. Em 100% de escala, `Ideal` deixa textos de 7–12px moles/borrados.
  - **Janelas em camadas** (`AllowsTransparency="True"`, ex. `DesktopWidgetsWindow`): use `TextFormattingMode="Display"` com `TextRenderingMode="Auto"` e `ClearTypeHint="Auto"`. Janelas em camadas só têm antialiasing em tons de cinza; nunca force `ClearType` nelas.
  - Sempre `TextOptions.TextHintingMode="Fixed"`, `UseLayoutRounding="True"` e `SnapsToDevicePixels="True"`.
  - **Nunca defina `FontFamily`, `TextOptions.*` ou `ClearTypeHint` nos estilos implícitos da `Application` (`App.xaml`)**: TextBlocks dentro de templates ignoram os estilos implícitos da janela e usam os da Application, sobrescrevendo a fonte e o modo de texto que cada janela define por herança.
  - Não aplique `Effect` (ex. `DropShadowEffect`) em elementos que contêm texto: o efeito rasteriza o conteúdo. Coloque a sombra numa camada separada atrás do conteúdo.

## 3. Inicialização e Execução na Área de Trabalho Interativa
- **Ambiente de Sandbox e Job Objects**:
  - Sessões automatizadas de linha de comando operam em Job Objects que encerram processos filhos ao finalizar a execução do comando.
  - Para lançar o executável do WinDock na sessão interativa visível do usuário de forma persistente, utilize `Invoke-CimMethod -ClassName Win32_Process -MethodName Create` ou especifique `STARTUPINFO.lpDesktop = @"WinSta0\default"`.

## 4. Arquitetura de Widgets de Desktop (Canvas & Transparência)
- **Pass-Through de Cliques no Wallpaper e Explorer**:
  - Em janelas de desktop de tela cheia que contêm widgets sobre o papel de parede, defina sempre `Background="{x:Null}"` e `AllowsTransparency="True"`. O valor `Transparent` no WPF registra um pincel transparente ativo que bloqueia cliques no Explorer.
  - Malhas visuais de auxílio (ex: grade blueprint, molduras pontilhadas) devem possuir `IsHitTestVisible="False"`.
- **Preservação de DataBindings durante o Arraste (`SetCurrentValue`)**:
  - Nunca utilize `Canvas.SetLeft(...)` ou `Canvas.SetTop(...)` diretamente em elementos com ligação de dados, pois valores locais sobrescrevem e destroem os bindings XAML.
  - Utilize `element.SetCurrentValue(Canvas.LeftProperty, valor)` ou atualize as coordenadas na propriedade do ViewModel vinculada.
- **Gatilho de Edição e Travamento de Cards**:
  - O arraste de cards no Canvas deve ser estritamente bloqueado fora do modo de edição (`IsDesktopWidgetEditMode == true`), garantindo que cliques normais em botões de controle de mídia e posters de jogos não desloquem os widgets acidentalmente.
- **Imunidade contra `Win + D` (Show Desktop)**:
  - Para garantir que a janela de widgets de desktop permaneça continuamente visível e nunca seja minimizada ou escondida atrás do papel de parede ao pressionar `Win + D`:
    1. **Ancoragem ao Desktop (`GWLP_HWNDPARENT`)**: Vincule o HWND da janela ao desktop (`Progman` ou `WorkerW` ativo via `Win32Interop.FindDesktopHwnd()`). Sendo dependente do desktop, ela permanece visível quando o desktop é ativado.
    2. **Remoção de Estilos de Minimização**: Remova `WS_MINIMIZEBOX`, `WS_MAXIMIZEBOX` e `WS_SYSMENU` do `GWL_STYLE`, instruindo o Explorer a ignorar a janela no comando de minimização geral.
    3. **Interceptação de `SWP_HIDEWINDOW` em `WM_WINDOWPOSCHANGING`**: No gancho `HwndSourceHook`, intercepte `WM_WINDOWPOSCHANGING` (`0x0046`) e remova o flag `SWP_HIDEWINDOW` da estrutura `WINDOWPOS` antes de repassar ao `user32`.
    4. **Resiliência de Estado no WPF**: Sobrescreva `OnStateChanged` na janela para forçar imediatamente `WindowState = WindowState.Normal` e `Visibility = Visibility.Visible` no despachante de UI caso qualquer evento do shell altere o estado.

## 5. Padrões de Vitrine Steam e Rolagem Horizontal
- **Proporção Oficial de Posters (2:3)**:
  - Cards de vitrine de jogos devem seguir a proporção 2:3 vertical (ex: 118x177px), com `Stretch="UniformToFill"`, sombreamento em degradê no rodapé para legibilidade do título e `ClipToBounds="False"` no botão.
- **Rolagem Horizontal com a Rodinha do Mouse**:
  - Listas horizontais em `ScrollViewer` devem interceptar `PreviewMouseWheel` e acionar `scroller.ScrollToHorizontalOffset(...)` para navegação fluida com a rodinha do mouse.
- **Prevenção de Ambiguidade de Tipos WPF vs WinForms**:
  - Em projetos híbridos WPF/WinForms, qualifique explicitamente tipos ambíguos (ex: `System.Windows.Controls.Panel`) e use aliases como `using Point = System.Windows.Point;`.

## 6. Padrões de Ícones da Dock e Ações Nativas do Windows 11
- **Harmonização de Fundo e Bordas dos Ícones**:
  - Nenhum botão da barra (incluindo o Botão Iniciar e o Cluster de Quick Settings) deve possuir fundo escuro estático ou borda fixa em repouso.
  - Estado Padrão: `Background="Transparent"`, `BorderBrush="Transparent"` e `BorderThickness="0"`.
  - Estado de Hover: Exibe suavemente a pílula de destaque com `Background="{DynamicResource PillHoverBrush}"`, `BorderBrush="{DynamicResource BarBorderBrush}"` e `BorderThickness="1"`.
  - Estado Pressionado: `Background="{DynamicResource PillActiveBrush}"`.
- **Gatilhos Nativos do Windows 11 (Quick Settings & Calendário)**:
  - O Cluster de Quick Settings (Bateria, Rede e Som) deve ser unificado como um único elemento clicável que aciona o atalho nativo `Win + A` (`Win32Interop.OpenQuickSettings()`), abrindo o flyout do Windows 11.
  - O widget de Relógio/Data da dock deve interceptar o clique com botão esquerdo e acionar `Win + N` (`Win32Interop.OpenNotifications()`), abrindo instantaneamente o painel nativo de Calendário e Notificações do sistema operacional.
- **Modo de Barra Transparente**:
  - A concha da `TaskbarWindow` usa `AllowsTransparency="False"` e `Background="Transparent"`, sem `WindowChrome`. Motivo: janelas em camadas forçam antialiasing em tons de cinza, e o usuário pediu a dock com a mesma nitidez (ClearType) da janela de configurações.
  - A superfície é alternada em tempo real por `ApplySurfaceMode()` (code-behind), sem recriar a janela: barra sólida → fundo opaco no compositor (`CompositionTarget.BackgroundColor`) e ClearType; barra transparente → transparência por pixel do DWM (`Win32Interop.SetDwmPerPixelTransparency`, `DwmExtendFrameIntoClientArea` com margens -1) e texto em tons de cinza (`Window.Style` com DataTrigger em `IsBarTransparent`). Não volte para `AllowsTransparency="True"`.
  - "Mostrar área de trabalho" (Win+D ou a faixa `ShowDesktopStrip` no canto direito) eleva o desktop acima das janelas no Windows 11: a dock reafirma `HWND_TOPMOST` no evento `MainViewModel.DesktopActivated`.
  - O container principal `MainDockBorder` deve usar recursos dinâmicos (`EffectiveBarBackgroundBrush`, `EffectiveBarBorderBrush`, `EffectiveBarBorderThickness`), permitindo alternar em tempo real entre a barra contínua e a transparência total que destaca apenas os ícones e widgets flutuantes.

## 7. Sistema Visual: Tokens de Design e Ícones
- **Tokens num lugar só (`src/WinDock/Themes/Tokens.xaml`)**:
  - Cores, raios, espaçamentos, tipografia e tamanhos de ícone ficam só nesse dicionário, mesclado no `App.xaml`. Nunca escreva cor hexadecimal numa view: use a chave semântica (`SurfaceBrush`, `SurfaceRaisedBrush`, `SurfaceSunkenBrush`, `SurfaceOverlayBrush`, `StrokeBrush`, `StrokeStrongBrush`, `TextPrimary/Secondary/MutedBrush`, `AccentColorBrush`, `AccentSoftBrush`, `Danger/Success/WarningBrush` e variantes `Soft`, `Scrim*Color` para texto sobre imagem, `Brand*` só para marcas de terceiros). Precisa de um valor novo? Crie o token primeiro.
  - Cores que o tema muda são `DynamicResource`; raios, espaçamentos e tamanhos são `StaticResource`. `MainViewModel.ApplyTheme()` sobrescreve as chaves de barra, pílula, janela e superfície e deriva `AccentSoftBrush` do destaque: um tema novo só precisa preencher o `ThemePreset`.
  - Pílulas: o WPF transforma raio maior que metade do lado numa elipse. Use `RadiusPillSm` (altura 18), `RadiusPill` (altura 28) ou `RadiusToolbar` (altura 40) com a altura fixa correspondente; nunca `CornerRadius="999"`.
- **Linguagem visual (estilo Maestri, tema padrão Grafite)**: neutros grafite; painéis e cards com `SurfaceBrush`, contorno de 1px `StrokeBrush` e raio `RadiusLg` (12) ou `RadiusXl` (16, widgets); linhas, chips e campos dentro de um painel com `SurfaceRaisedBrush`; seleção cinza sutil e arredondada (sem barra de destaque); rótulos de seção em maiúsculas pequenas e cinza (`FontSizeCaption`, `TextMutedBrush`); barras flutuantes em pílula. Use o destaque com moderação: só para estado ativo e para a ação principal.
- **Tipografia**: `UiFont` (Segoe UI Variable) para interface e widgets. As fontes mono (`MainAppFont`/`CompactFontFamily`) ficam restritas à faixa da dock.
- **Ícones: um único pacote, Lucide (traço fino)**:
  - Todo ícone de interface é `<controls:Icon Kind="nome-lucide" Size="16" />` (`src/WinDock/Controls/Icon.cs`). Ele desenha o traço com 1,5px constante em qualquer tamanho e herda a cor de `Foreground`/`TextElement.Foreground`. Nunca use emoji, caractere, letra ou fonte de ícones (*Segoe Fluent Icons*/MDL2) como ícone, nem `Path` desenhado à mão; as únicas exceções são logos de marca (Discord, YouTube, Windows), que continuam como `Path`.
  - Os ícones dos apps na dock continuam sendo os ícones reais dos aplicativos.
  - Os dados vêm de `src/WinDock/Controls/LucideIcons.cs`, gerado. Para adicionar um ícone: inclua o nome em `tools/lucide-icons.txt` e rode `python tools/gen_lucide.py <pasta do pacote lucide-static>/package src/WinDock/Controls/LucideIcons.cs "$(cat tools/lucide-icons.txt)"`. Use o nome exato do Lucide 1.x (ex.: `trash`, não `trash-2`).
  - No ViewModel, propriedades de ícone carregam o nome Lucide (`IconKind`, `WeatherIconKind`, `PomodoroIconKind`), nunca um código de glifo.
- **Conferência visual sem abrir janelas (modo snapshot)**:
  - `WinDock.exe --render-snapshots <pasta> [--theme <id>] [--accent #RRGGBB]` monta Configurações, widgets (normal e modo de edição), a dock e uma folha com todos os ícones fora da tela e salva PNGs, sem mutex, sem tocar na dock em execução e sem gravar configurações. Compile numa pasta separada (`dotnet build -o <pasta>`), porque o exe da pasta Debug fica travado pela dock aberta.
  - Rode o snapshot depois de qualquer mudança de XAML: ele pega erros de XAML em tempo de execução que o compilador não vê. `icons.txt` lista ícones inválidos e precisa sair vazio.

## 8. Testes
- **Testes reais são permitidos** (liberados pelo usuário): mouse e teclado reais, minimizar janelas, reiniciar a dock e testar com vídeo ou jogo em tela cheia.
- **Limites que valem sempre**:
  - Antes de cada clique ou arraste real, confira qual janela está sob o cursor (`WindowFromPoint` + `GetAncestor(GA_ROOT)` + processo dono).
  - Nunca confirme compras, pagamentos, envio de mensagens ou exclusão de dados do usuário.
  - Nunca digite nada em navegador, Steam ou mensageiros.
  - Se aparecer uma página sensível (loja, pagamento, conta), desvie: use outra área da tela ou uma janela de teste sua.
- **Prefira testar por código** quando bastar: chame a lógica diretamente (ex. `DockDropService.Execute`, `ShelfService.Add` com um `DataObject`) e confira o visual com `--render-snapshots`, que monta as telas fora da tela. O modo snapshot grava os resultados dos autotestes (ex. `drop-test.txt`) na pasta de saída.
- Janelas de teste lançadas da sessão automatizada podem não aparecer na área de trabalho do usuário (Job Object, seção 3): use `Invoke-CimMethod Win32_Process Create` e confirme que a janela está sob o ponto antes de agir.
- Feche tudo o que abrir para testar, restaure o que minimizou e não deixe itens de teste nas configurações ou na prateleira do usuário.
