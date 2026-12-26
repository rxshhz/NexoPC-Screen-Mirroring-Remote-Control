# Segurança

## O que o projeto protege, e o que não protege

O NexoPC foi feito para redes de confiança. Só o celular pareado controla o PC, mas o tráfego na
rede local é HTTP, sem criptografia: quem conseguir capturar esse tráfego pode ler o conteúdo e copiar a
chave. Isso é uma limitação conhecida, descrita no [README](README.md#segurança).

O que existe hoje:

- o servidor só aceita conexões da rede local e do Tailscale;
- pareamento: chave aleatória de 128 bits, entregue pelo QR Code ou em troca de um código de 6 números de uso
  único (5 erros bloqueiam o código por 1 minuto). O celular a guarda em um cookie `HttpOnly`. Todos os celulares
  usam a mesma chave, e **Desconectar todos** a troca. O próprio PC não precisa dela;
- pedidos vindos de outros sites são recusados (cabeçalho próprio, conferência de `Origin` e de `Host`);
- a extensão do YouTube Music só conecta a partir do próprio PC e com uma senha aleatória, diferente em
  cada instalação, guardada em `extensao-ytmusic/config.js`. Outros usuários e programas do mesmo PC
  podem ler esse arquivo.

A chave do pareamento fica em `%APPDATA%\NexoPC\config.ini` e no QR Code: não publique nenhum dos dois.

Nunca publique o `config.js`. A página de erros da extensão no navegador também pode mostrar essa
senha no endereço da conexão: esconda-a antes de compartilhar uma captura. Para trocar a senha, apague
o `config.js`, execute o instalador de novo (ou reinicie o app, na versão sem instalador) e recarregue
a extensão.

## Como relatar uma falha

Não publique os detalhes em uma issue. Use a opção **Report a vulnerability**, na aba **Security** do
repositório, se estiver disponível. Se não estiver, abra uma issue sem detalhes pedindo um contato
privado. Diga a versão do app, a do Windows e como repetir o problema.
