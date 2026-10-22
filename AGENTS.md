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
- **Tipografia**:
  - Mantenha `TextOptions.TextFormattingMode="Display"`, `TextOptions.TextRenderingMode="ClearType"` e `RenderOptions.ClearTypeHint="Enabled"` para nitidez cristalina em telas de alta densidade.

## 3. Inicialização e Execução na Área de Trabalho Interativa
- **Ambiente de Sandbox e Job Objects**:
  - Sessões automatizadas de linha de comando operam em Job Objects que encerram processos filhos ao finalizar a execução do comando.
  - Para lançar o executável do WinDock na sessão interativa visível do usuário de forma persistente, utilize `Invoke-CimMethod -ClassName Win32_Process -MethodName Create` ou especifique `STARTUPINFO.lpDesktop = @"WinSta0\default"`.
