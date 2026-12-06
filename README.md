# ShotForge

Capturador de tela e editor de imagens para Windows, para uso pessoal. Escrito do zero em C# (.NET 8 + WPF).
Tem o mesmo tipo de recurso de ferramentas como o Snagit, mas **não contém código, modelos, fontes, vídeos nem
recursos de nenhum software de terceiros**: as funcionalidades foram implementadas de forma independente.

## Uso

### Instalar

Execute `installer\output\ShotForge-Setup-1.0.0.exe`. É uma instalação **por usuário** (não pede administrador) em
`%LOCALAPPDATA%\Programs\ShotForge`, com atalho no Menu Iniciar e a opção **"Iniciar o ShotForge junto com o Windows"**
marcada por padrão. Essa opção cria uma entrada de inicialização do seu usuário; ela aparece em Gerenciador de Tarefas →
Aplicativos de inicialização, onde o Windows também deixa desligá-la, ou você reinstala com a caixa desmarcada.

- Precisa do **.NET 8 Desktop Runtime (x64)**. Se não achar, o instalador avisa e oferece abrir a página de download.
- Se o ShotForge estiver aberto, o instalador **espera você fechá-lo** (ícone da bandeja → Sair) em vez de encerrá-lo à força.
- Para atualizar, rode o instalador novo por cima; ele reaproveita a escolha anterior sobre iniciar com o Windows.
- Desinstalar (Configurações → Aplicativos) remove o programa, o atalho e a inicialização automática, e pergunta se você
  quer apagar também as configurações. **Suas capturas em `Imagens\ShotForge` nunca são apagadas.**
- O instalador não é assinado digitalmente, então o Windows SmartScreen pode mostrar "Windows protegeu o seu computador":
  é esperado para um programa pessoal; clique em "Mais informações" → "Executar assim mesmo".

Para gerar o instalador de novo (precisa do .NET 8 SDK e do Inno Setup 6):

```
.\installer\build-installer.ps1
```

Ele publica o app em `artifacts\publish` e compila `installer\ShotForge.iss`. O ícone vem de `src\ShotForge.App\Assets\ShotForge.ico`,
gerado por `python tools\make_icon.py` (precisa do Pillow).

### Uso

O ShotForge fica na bandeja do sistema, perto do relógio. Clique duas vezes no ícone para abrir a biblioteca.

| Atalho padrão | Ação |
|---|---|
| `Print Screen` | Capturar região (arraste) ou janela (clique) |
| `Ctrl+Shift+2` | Capturar a tela cheia do monitor onde está o cursor |
| `Ctrl+Shift+3` | Capturar uma janela (só clique) |
| `Ctrl+Alt+Print Screen` | Captura com rolagem: selecione a área e a rolagem é automática (`Esc` para parar e manter o que já foi capturado) |
| `Ctrl+Print Screen` | Copiar texto da tela (OCR) direto para a área de transferência |

> Se o Windows estiver com **"Usar o botão Print Screen para abrir a captura de tela"** ligado
> (Configurações → Acessibilidade → Teclado), ele fica com o `Print Screen` sozinho e o ShotForge avisa que o atalho está em uso.
> Desligue essa opção, ou escolha outra combinação em "Configurações de atalhos".

### Mudar os atalhos

Botão direito no ícone da bandeja → **Configurações de atalhos…**. Clique na caixa de uma ação e pressione a combinação
que quiser; a mudança vale assim que você clicar em **Salvar**, sem reiniciar.

- `Esc` cancela a gravação, `Backspace` remove o atalho daquela ação (ela continua disponível no menu da bandeja) e `Tab` passa para o próximo campo.
- Cada linha tem **Padrão** (volta ao atalho original) e **Remover**; **Restaurar padrões** refaz todos.
- Os atalhos atuais ficam desligados enquanto a janela está aberta, para você poder gravar de novo uma combinação que já usa.
- A janela avisa na hora de combinações que não servem (uma tecla comum ou só com `Shift` atrapalharia a digitação; teclas
  de função e `Print Screen` podem ficar sozinhas) e de atalhos repetidos entre duas ações.
- Se o Windows recusar uma combinação (outro programa já a usa), **nada é alterado**: os atalhos antigos continuam valendo e
  o campo problemático é marcado.
- O arquivo `%APPDATA%\ShotForge\settings.json` (menu da bandeja → "Abrir arquivo de configuração") continua valendo para
  edição manual, mas aí é preciso reiniciar. Texto vazio em um atalho significa "sem atalho".

Se um atalho já estiver em uso quando o programa inicia, o ShotForge avisa na bandeja quais não foram registrados.

Toda captura é salva na hora em `Imagens\ShotForge` (PNG), antes de abrir o editor, então nada se perde se você fechar
a janela sem salvar.

### Editor

Ferramentas (letra de atalho entre parênteses): Selecionar (V), Seta (A), Linha (L), Retângulo (R), Elipse (E),
Caneta (P), Marca-texto (H), Ocultar (B, pixelização), Texto (T), Passo numerado (S), Recortar (C).

- `Shift` ao desenhar trava a linha em 45° ou faz quadrado/círculo.
- Com **Selecionar**, arraste para mover e use as alças para redimensionar; botão direito seleciona sob o cursor em qualquer ferramenta.
- `Ctrl+Z` / `Ctrl+Y` desfazem e refazem (inclusive recortes). `Delete` remove a marcação selecionada.
- `Ctrl+C` copia a imagem final; `Ctrl+E` exporta PNG; `Ctrl+S` salva o projeto editável `.shotx`.
- "Copiar texto (OCR)" reconhece o texto da imagem (ou só da área de recorte, se houver uma).
- `Ctrl+roda` dá zoom; `Ctrl+0` ajusta à janela; `Ctrl+1` volta a 100%.

> **Ocultar informação sensível:** a ferramenta Ocultar pixeliza com blocos grandes, e o PNG exportado não tem como
> ser revertido. Já o `.shotx` guarda a captura original para você poder editar de novo. Não compartilhe o `.shotx`
> de uma imagem que contém dados sensíveis; compartilhe o PNG exportado.

### Formatos

- `.png`: a captura original.
- `.shotx`: um ZIP com `base.png` (imagem original) e `index.json` (marcações editáveis, com versão de formato).

## Se algo não funcionar

O ShotForge só tem ícone na bandeja (sem janela principal), então quando algo falha a primeira dúvida é "ele está rodando?".

- **Na primeira execução** ele abre uma janela dizendo que está na bandeja, com a lista dos atalhos e o estado de cada um
  (✔ funcionando, ✖ em uso por outro programa). Ela volta a aparecer só se surgir um problema *novo* com os atalhos, não a cada login.
- **Ícone não aparece?** Clique na seta `^` ao lado do relógio; o Windows esconde ícones novos ali. Arraste o ícone para a barra para fixá-lo.
- **`Print Screen` não faz nada, ou abre a Ferramenta de Captura do Windows?** No Windows 11 a opção
  *Configurações → Acessibilidade → Teclado → "Usar o botão Print Screen para abrir a captura de tela"* vem **ligada** e toma a tecla.
  Desligue-a e reinicie o ShotForge, ou escolha outro atalho em "Configurações de atalhos".
- **`Print Screen` sozinho funciona pelo menu da bandeja mas não pelo atalho?** É o mesmo caso: o Windows trata essa tecla à
  parte, e isso pode acontecer **mesmo com o atalho registrado**. A janela de status avisa uma vez quando o `Print Screen` sozinho
  está configurado e a opção do Windows não está desligada. Os atalhos com modificador (`Ctrl+Print Screen`, `Ctrl+Shift+2`...)
  não são afetados.
- **Testando por acesso remoto (RustDesk, AnyDesk, Área de Trabalho Remota)?** Atalhos globais valem no computador onde a tecla
  é apertada: com o ShotForge aberto nos dois, `Print Screen` apertado no seu teclado pode capturar o **seu** computador em vez
  do remoto. Para testar atalhos, use o teclado físico do computador em questão; o menu da bandeja funciona pelo remoto.
- **"O texto foi reconhecido, mas a área de transferência está ocupada"** (ou imagem que não copia): gerenciadores de área de
  transferência (Ditto, histórico do Windows) e programas de acesso remoto (RustDesk) abrem a área de transferência a cada
  cópia. Desde a 1.0.2 o ShotForge copia pela API do Windows com tentativas curtas, confere o conteúdo antes de dar a cópia como
  falha, **nunca descarta o texto reconhecido** (se não copiar, mostra o texto numa janela) e nomeia o programa que está segurando.
- **Menu da bandeja → Diagnóstico…** mostra um relatório (sistema, estado de cada atalho, se a pasta de capturas existe e aceita gravação,
  um teste de captura da tela, idiomas de OCR e o fim do `error.log`) com o botão **Copiar relatório**. O relatório não contém imagens nem o
  conteúdo das capturas.
- Erros de captura aparecem numa caixa de aviso (não só num balão, que o Windows descarta no modo "Não perturbe") e ficam em
  `%APPDATA%\ShotForge\error.log`.
- Se o ShotForge não conseguir nem iniciar, ele encerra mostrando o motivo, em vez de ficar aberto sem ícone e sem atalhos.

## Como funciona (e o que foi testado)

```
src/ShotForge.Core   captura (GDI), empilhamento da rolagem, OCR (Windows.Media.Ocr), documento/anotações, atalhos, configuração
src/ShotForge.App    WPF: bandeja, seletor de região, editor, biblioteca
tests/ShotForge.Tests  170 testes (xUnit; 3 deles só rodam com SHOTFORGE_TEST_CLIPBOARD=1)
```

- **Captura:** `BitBlt` com `CAPTUREBLT` em um DIB; o app é *per-monitor DPI aware* (manifesto), então todas as
  coordenadas são pixels físicos, inclusive com monitores de escalas diferentes. O seletor mostra uma captura
  congelada da tela, então menus e dicas que sumiriam ao clicar continuam visíveis.
- **Rolagem:** a cada quadro, uma faixa horizontal do quadro novo é procurada no anterior (não o quadro inteiro), o que
  ignora cabeçalhos e rodapés fixos. O passo da roda é ajustado medindo quantos pixels cada clique realmente rola.
  Testado com páginas sintéticas (cabeçalho fixo, linhas finas de 1 px, conteúdo repetitivo, saltos irregulares) e com uma
  janela real: duas capturas da mesma página com passos diferentes saíram idênticas pixel a pixel.
- **OCR:** motor offline do próprio Windows. O idioma vem do perfil do Windows ou de `OcrLanguage` (ex.: `"pt-BR"`);
  é preciso ter o pacote de OCR do idioma instalado.

## Limitações conhecidas

- **Não implementado:** gravação de vídeo, vídeo a partir de imagens, compartilhamento direto para nuvens/aplicativos,
  rolagem horizontal/diagonal, captura panorâmica, templates, carimbos, "Simplificar", redação automática, correção ortográfica,
  e outras opções além dos atalhos na tela de configurações (pasta de capturas, idioma do OCR: só pelo arquivo `settings.json`).
- Na captura com rolagem, um **rodapé fixo** se repete a cada quadro (cabeçalhos fixos são tratados). Conteúdo que
  anima enquanto rola, ou rolagem maior que ~80% do quadro, interrompe a captura; o que já foi capturado é mantido e
  o motivo é avisado.
- A captura com rolagem move o cursor para o centro da área e envia a roda do mouse; não use o mouse durante ela.
- Capturar uma janela de um programa executado como administrador não rola se o ShotForge estiver sem privilégios
  (o Windows bloqueia entrada simulada entre níveis de integridade).
- O OCR do Windows confunde glifos ambíguos (`l`/`I`/`1`, `O`/`0`) em fontes sem serifa, e tem limite de 10.000 px por lado.

## Desenvolvimento

```
dotnet test                                   # 170 testes (3 ignorados: gravam na área de transferência real; ligue com SHOTFORGE_TEST_CLIPBOARD=1); precisam de uma sessão de área de trabalho interativa
dotnet run --project src/ShotForge.App        # executar
```

Erros inesperados são gravados em `%APPDATA%\ShotForge\error.log`.
