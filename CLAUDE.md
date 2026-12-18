@AGENTS.md

# Harmonia de design (WinDock)

Regras para toda tela nova ou alterada. Complementam a seção 7 do AGENTS.md (tokens, Lucide, snapshot). Antes de entregar
uma mudança visual, rode `--render-snapshots` e confira os pontos abaixo na imagem, não só no XAML.

## 1. Espaço e simetria
- **Grade de 4 px** (`Space1`..`Space6`). Folgas fora da grade (3, 5, 7 px) só para compensar contorno de 1 px.
- **Moldura simétrica**: um ícone dentro de uma pílula ou moldura tem a mesma folga nos quatro lados. Slots de app da dock
  são quadrados (38×38); não crie slot mais largo que alto.
- **Folga lateral ≥ raio do canto**: o conteúdo nunca entra na curva. Raio 8 → padding horizontal mínimo 8 (o grupo de
  rede, volume e hora usa 6 + 2 de margem dos ícones = 8, numa linha só: ícones e hora à direita).
- **Respiro entre linhas empilhadas**: ícone e texto empilhados têm no mínimo 2 px entre si; folga de cima igual à de baixo.

## 2. Alinhamento
- **Uma linha vertical por coluna**: numa barra lateral, o ícone da busca, o rótulo de seção e os ícones da lista começam
  no mesmo x (10 px na janela de Configurações). Ícones com `HorizontalAlignment="Left"` numa coluna de largura fixa
  (ícone 16 + respiro 10 = 26).
- Texto de linhas da mesma lista alinha pela esquerda; controles (switch, segmentos) alinham pela direita.

## 3. Cor
- **Monocromático por padrão**: ícones de interface em `TextSecondaryBrush`; selecionado/ativo em `TextPrimaryBrush`.
  Nada de um ícone de cada cor em menus, listas ou barras laterais.
- **Destaque (`AccentColorBrush`) só para estado**: app em foco, switch ligado, ação principal. Não pinte rótulos,
  contadores ou ícones decorativos com o destaque.
- **Vermelho só para erro ou perigo real** (badge de falha, mudo). Ações destrutivas em menu ficam neutras e pedem confirmação.
- O destaque automático vem do papel de parede que está **na tela** (`WallpaperAccent`): com o Wallpaper Engine, a
  entrada é escolhida pelo tipo da janela que ele desenha atrás dos ícones, não só pelo número do monitor.

## 4. Densidade
- **Uma linha, uma decisão**: linha de lista = título + descrição curta (1 linha, reticências) + o controle principal.
  Opções secundárias (prévia, tamanho, posição) só aparecem quando o item está ligado, numa faixa que expande.
- Não repita o nome do grupo no título do item (use `ShortTitle` sob um cabeçalho "Steam").
- Escolha entre poucas opções = **controle segmentado** neutro (`SegmentButtonStyle`), não vários botões com borda colorida.
- Rótulos curtos, em português, com maiúscula só na primeira palavra ("Tamanho da dock", não "Tamanho da Dock").

## 5. Menus
- `DarkContextMenuStyle` + `DarkMenuItemStyle` + `DarkMenuSeparatorStyle` em todos os menus.
- Ícone Lucide 14 px, cinza. Estado ligado/desligado = marca à direita (`IsChecked`, `Mode=OneWay`), nunca rótulo
  "Alternar ...". Atalho de teclado ou valor em `InputGestureText`.
- Menus da dock abrem para cima: o item mais usado fica embaixo, junto do cursor; "Sair" fica no topo.

## 6. Movimento
- **Tudo que aparece, troca ou recolhe anima.** Tokens: `MotionFast` (140 ms: menus, hover, popups), `MotionMedium`
  (220 ms: páginas, painéis, expandir), `MotionSlow` (320 ms: superfícies grandes); `EaseOutCubic` para entrar,
  `EaseInCubic` para sair; deslize de `MotionSlideDistance` (8 px).
- Superfície que aparece: `controls:Motion.Enter="Up|Down|Fade"` na raiz do conteúdo (fade + deslize a cada vez que fica
  visível). Up para o que abre acima da dock, Down para o que desce do topo, Fade para sobreposições.
- Expandir/recolher: `LayoutTransform` `ScaleY` 0→1 + opacidade (ver `CompactWidgetRowTemplate`). Troca de página: fade +
  deslize no container (ver `SettingsPages_SelectionChanged`).
- Nada anima com um app em tela cheia na frente: `Motion.Suspended` acompanha o modo jogo. Sem animação em loop fora
  de indicador de estado (ex. pulso do app em foco, que também para no modo jogo).

## 7. Halftone
- O `HalftoneView` é a textura da marca. Use como **fundo decorativo** de estados vazios e áreas de destaque (prateleira e
  pilha de pastas vazias): `BackgroundColor="#00000000"`, opacidade 0,3–0,4, `CellSize` 7, máscara radial para sumir nas
  bordas, `IsHitTestVisible="False"`.
- Nunca atrás de texto pequeno sem máscara, nunca em lista com muitos itens (cada instância rasteriza seus quadros), e
  só com `Ripple` quando a superfície fica aberta por pouco tempo.

## 8. Checklist antes do commit
1. Snapshot sem erro (`error.txt` ausente) e `icons.txt` sem ícones inválidos.
2. Simetria: folgas iguais nos lados opostos; nenhum ícone encostado em curva.
3. Alinhamento: ícones e textos da mesma coluna no mesmo x.
4. Cores: só cinzas + destaque para estado.
5. Movimento: o que aparece anima; nada anima em modo jogo.
