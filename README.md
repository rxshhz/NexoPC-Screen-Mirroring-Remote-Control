# NexoPC – Espelhamento e controle remoto

**Português** · [English](README.en.md)

![Windows 10 | 11](https://img.shields.io/badge/Windows-10%20%7C%2011-2776dc)
![iPhone | Android](https://img.shields.io/badge/iPhone%20%7C%20Android-navegador-2776dc)
![C# .NET Framework 4](https://img.shields.io/badge/C%23-.NET%20Framework%204-512bd4)
[![Licença MIT](https://img.shields.io/badge/Licen%C3%A7a-MIT-3fb950)](LICENSE)

![NexoPC: a janela no PC e a página no celular](docs/img/capa-pt.png)

**Controle o seu PC com Windows pelo celular: música, volume, mouse, teclado, tela e som.** O celular usa só o
navegador, sem instalar nada e sem cadastro. Funciona no iPhone e no Android, pela sua própria rede.

### [⬇ Baixar o instalador](https://github.com/rxshhz/NexoPC-Screen-Mirroring-Remote-Control/releases/latest)

> **Aviso:** só controla o PC o celular liberado pelo QR Code ou pelo código de 6 números, mas a conexão na rede
> local não é criptografada. Use só em redes de confiança. Veja [Segurança](#segurança).

## Índice

[Telas](#telas) · [Recursos](#recursos) · [Como funciona](#como-funciona) · [Requisitos](#requisitos) ·
[Instalação](#instalação) · [Conectar o celular](#conectar-o-celular) · [YouTube Music](#youtube-music) ·
[Fora de casa](#fora-de-casa) · [Problemas comuns](#problemas-comuns) · [Segurança](#segurança) ·
[Privacidade](#privacidade) · [Limitações](#limitações) · [Como compilar](#como-compilar) · [Contribuir](#contribuir)

## Telas

### No celular

| Player | Tocando agora | YT Music | Tela do PC | Mouse e Teclado |
| :---: | :---: | :---: | :---: | :---: |
| <img src="docs/img/pt-player.webp" alt="Player" width="170"> | <img src="docs/img/pt-tocando.webp" alt="Tocando agora" width="170"> | <img src="docs/img/pt-ytmusic.webp" alt="YT Music" width="170"> | <img src="docs/img/pt-tela.webp" alt="Tela do PC" width="170"> | <img src="docs/img/pt-mouse.webp" alt="Mouse e Teclado" width="170"> |

### No PC

| Conectar com QR Code | Como usar |
| :---: | :---: |
| <img src="docs/img/pt-conectar.webp" alt="Conectar com QR Code" width="420"> | <img src="docs/img/pt-como-usar.webp" alt="Como usar" width="420"> |

| Transmissão | Preferências |
| :---: | :---: |
| <img src="docs/img/pt-transmissao.webp" alt="Transmissão" width="420"> | <img src="docs/img/pt-preferencias.webp" alt="Preferências" width="420"> |

| Instalador em português e inglês | Opções da instalação |
| :---: | :---: |
| <img src="docs/img/pt-instalador.webp" alt="Instalador em português e inglês" width="420"> | <img src="docs/img/pt-instalador-opcoes.webp" alt="Opções da instalação" width="420"> |

As músicas, os endereços e o código das imagens são de demonstração.

## Recursos

- **Player:** música que está tocando no Windows, com capa e tempo, volume e mudo.
- **YT Music:** busca, início, biblioteca, fila e curtidas do YouTube Music aberto no PC (precisa da extensão).
- **Tela:** espelhamento com zoom, toque direto ou touchpad, e som do PC no celular.
- **Mouse e Teclado:** touchpad com gestos, digitação ao vivo e teclas especiais.
- **Energia:** desligar o PC, com contagem que pode ser cancelada, e desligar só o monitor.
- **Log:** conexões, avisos e erros.
- **Português e inglês:** no app do PC, na página do celular, no instalador e no manual.

## Como funciona

O PC é o servidor. O celular abre uma página entregue pelo próprio PC, pela sua rede. Não há servidor do projeto no meio.

```mermaid
flowchart LR
  C["Celular<br/>navegador"] <-->|"Wi-Fi de casa ou Tailscale<br/>porta 8765"| N["NexoPC<br/>no Windows"]
  N --> W["Música, volume, mouse,<br/>teclado, tela e som"]
  N <-->|"só dentro do PC"| E["Extensão do<br/>Chrome ou Edge"]
  E <--> Y["YouTube Music<br/>aberto no PC"]
```

## Requisitos

- PC com Windows 10 ou 11. O desenvolvimento é feito no Windows 10.
- Celular na mesma rede, com navegador atual (Safari no iPhone; Chrome ou Samsung Internet no Android).
- Para a aba YT Music: Chrome ou Edge no PC, versão 111 ou mais nova.

## Instalação

1. Baixe o `NexoPC-Setup.exe` na [página de versões](https://github.com/rxshhz/NexoPC-Screen-Mirroring-Remote-Control/releases/latest) e execute. Se preferir,
   [compile o seu](#como-compilar).
2. O SmartScreen pode avisar que "O Windows protegeu o computador", porque o `.exe` **não é assinado**. Só
   continue se o arquivo veio deste repositório ou se você mesmo o compilou: **Mais informações** >
   **Executar assim mesmo**.
3. Na primeira tela, escolha **Português** ou **English**. Depois dá para trocar no app.
4. Mantenha ligada a opção do Firewall do Windows. Ela libera a porta 8765 só para a rede local e o Tailscale.

O passo a passo completo está no [manual](manual.html), em português e inglês. O GitHub mostra o código dele: com o
app aberto, use **Como usar** > **Abrir manual completo**, na janela do PC.

## Conectar o celular

Com o celular no mesmo Wi-Fi, aponte a câmera para o QR Code **No Wi-Fi de casa**, na aba **Conectar**.

O QR Code leva a chave do seu PC: não o publique. Se preferir digitar o endereço, a página pede o código de 6
números mostrado na mesma aba.

- **iPhone:** abra no Safari. Para criar um ícone: Compartilhar > Adicionar à Tela de Início.
- **Android:** abra no Chrome. Para criar um ícone: menu ⋮ > Adicionar à tela inicial.

## YouTube Music

A aba YT Music precisa de uma extensão, que o instalador já deixa pronta no PC.
Na janela do NexoPC, aba **Como usar**, clique em **Copiar pasta da extensão**. Em `chrome://extensions`
(ou `edge://extensions`), ligue o modo do desenvolvedor, escolha **Carregar sem compactação**, cole com
Ctrl+V e confirme. Use sempre a pasta instalada: a deste repositório não tem a senha do seu PC. O passo a passo está no manual e em
[COMO INSTALAR.txt](extensao-ytmusic/COMO%20INSTALAR.txt).

A senha que liga a extensão ao app fica em `config.js`. Ela é criada em cada PC e **não faz parte do
repositório**.

## Fora de casa

Instale o [Tailscale](https://tailscale.com/download) no PC e no celular, com a mesma conta, e use o QR Code
**Fora de casa**. Não abra a porta 8765 no roteador.

## Problemas comuns

| O que acontece | O que fazer |
| --- | --- |
| A página não abre no celular | Confira se os dois estão no mesmo Wi-Fi (não na rede de visitantes) e se o app está aberto perto do relógio do Windows. Execute o instalador de novo com a opção do firewall ligada. |
| O celular pede um código | Leia o QR Code na aba **Conectar** ou digite o código de 6 números que está nela. |
| Parou de abrir depois de alguns dias | O roteador pode ter mudado o endereço do PC. Leia o QR Code de novo. |
| "Extensão desconectada" na aba YT Music | Confira se a extensão está ativada e recarregue a página do YouTube Music (F5). |
| O som falha | Escolha a qualidade **Padrão** ou aproxime o celular do roteador. |
| O mouse não funciona em uma janela | Janelas de administrador são protegidas pelo Windows. Clique em outra janela no PC. |

## Segurança

- **Pareamento.** Só entra o celular que leu o QR Code ou digitou o código de 6 números, que muda depois de usado
  e bloqueia por 1 minuto após 5 erros. **Desconectar todos**, em Preferências, troca a chave. Quem é liberado pode usar mouse e
  teclado, ver a tela, ouvir o som e desligar o PC.
- **Sem criptografia na rede local.** A página é HTTP: alguém na rede poderia ler o que é digitado ou exibido, e
  copiar a chave do celular. **Não use em rede pública**, de hotel, escola ou trabalho, nem digite senhas pelo celular. Pelo Tailscale, o tráfego é criptografado.
- Mouse e teclado, tela, áudio e desligamento podem ser proibidos na janela do PC. Música, volume e desligar o
  monitor não têm essa opção.
- O servidor recusa endereços que não sejam da rede local ou do Tailscale.

Para relatar uma falha, veja [SECURITY.md](SECURITY.md).

## Privacidade

O projeto não tem servidor próprio, conta, anúncios nem telemetria. O que sai para a internet:

- título e artista da música atual, enviados pelo PC à busca pública do iTunes (Apple) para achar a capa;
- as capas, baixadas pelo celular dos servidores da Apple e do YouTube;
- o uso do YouTube Music, feito na página aberta no PC com a sua conta. O login não sai do navegador.

Preferências ficam em `%APPDATA%\NexoPC` e o registro de eventos em `%LOCALAPPDATA%\NexoPC`. A aba
Log fica visível aos celulares liberados.

## Por que não funciona no GitHub Pages

O `index.html` é só o controle: quem mexe no volume, no mouse e na tela é o programa do Windows, que também
entrega a página. No GitHub Pages não há esse programa. Além disso, uma página HTTPS não pode falar livremente
com um endereço HTTP da sua rede, e o servidor recusa comandos vindos de outros sites.

## Limitações

- O PC precisa estar ligado e com o app aberto. O app não liga um PC desligado.
- Tela de bloqueio, pedidos de administrador (UAC) e janelas de administrador não podem ser controlados.
- **Safari no iPhone:** a tela cheia é simulada pela página, e o áudio só começa depois de um toque.
- **Samsung Internet:** a opção "Locais escuros" recolore a página. O app se adapta, mas pode haver diferenças.
- **Android:** o sistema pode encerrar o navegador em segundo plano e parar o áudio.
- **Firefox no PC:** a extensão não funciona. O controle pelo celular não depende do navegador do PC.
- O YouTube Music não tem API pública. Se o site mudar, a aba YT Music pode parar até a extensão ser corrigida.

## Como compilar

Não é preciso Visual Studio: o compilador C# do .NET Framework 4 já vem no Windows.

```powershell
powershell -ExecutionPolicy Bypass -File build-installer.ps1
```

Gera `dist\NexoPC.exe` e `dist\NexoPC-Setup.exe`.

Para usar sem instalar, execute `build.bat`: ele cria `NexoPC.exe` na raiz do projeto. Ao abrir, o app
cria o `config.js` da extensão, se ainda não existir. Nesse caso, o Firewall do Windows pergunta se permite a
conexão.

| Arquivo | Conteúdo |
| --- | --- |
| `Program.cs`, `AppWindow.cs`, `QrCode.cs` | servidor, janela e QR Code |
| `index.html` | página usada no celular |
| `manual.html` | manual do usuário |
| `extensao-ytmusic/` | extensão para Chrome e Edge |
| `installer/` | instalador e desinstalador |
| `docs/img/` | imagens deste README |

## Contribuir

Achou um erro ou tem uma ideia? Abra uma [issue](https://github.com/rxshhz/NexoPC-Screen-Mirroring-Remote-Control/issues). Diga a versão do NexoPC, a do Windows, o celular, o
navegador e como repetir o problema. **Não publique** o QR Code, o `config.js` nem o `config.ini`: eles dão acesso
ao seu PC. As mudanças de cada versão estão no [CHANGELOG](CHANGELOG.md).

## Licença

[MIT](LICENSE).

## Aviso

Projeto independente, **sem vínculo, patrocínio ou aprovação de Google, YouTube, Apple ou Samsung**. Os nomes
pertencem aos seus donos e aparecem só para indicar compatibilidade.
