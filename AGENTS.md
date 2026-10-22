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
- **Tipografia Vetorial e Escala Dinâmica (Todas as Janelas e Widgets)**:
  - Em janelas com transparência (`AllowsTransparency="True"`, incluindo `TaskbarWindow`, `DesktopWidgetsWindow` e `CustomizationWindow`), NUNCA utilize `TextFormattingMode="Display"` ou `ClearType` forçado. O modo `Display` quantiza métricas para inteiros a 1.0x e estica as fontes como bitmap borrado/pixelado, e o `ClearType` sobre superfícies transparentes degrada o antialiasing e esmaga as métricas dos caracteres (gerando o efeito de letras coladas/encavaladas).
  - Utilize SEMPRE:
    - `TextOptions.TextFormattingMode="Ideal"`
    - `TextOptions.TextRenderingMode="Auto"`
    - `TextOptions.TextHintingMode="Fixed"`
    - `RenderOptions.ClearTypeHint="Auto"`
    - `UseLayoutRounding="True"` e `SnapsToDevicePixels="True"`
  - Isso garante que o motor do WPF calcule as curvas vetoriais das fontes e dos glifos *Segoe Fluent Icons* na resolução exata da escala final, mantendo nitidez absoluta de 38px a 80px e espaçamento suave (subpixel kerning).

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
  - A concha da `TaskbarWindow` deve manter `AllowsTransparency="True"` e `Background="Transparent"` sem tags legadas de `WindowChrome`.
  - O container principal `MainDockBorder` deve usar recursos dinâmicos (`EffectiveBarBackgroundBrush`, `EffectiveBarBorderBrush`, `EffectiveBarBorderThickness`), permitindo alternar em tempo real entre a barra contínua e a transparência total que destaca apenas os ícones e widgets flutuantes.
