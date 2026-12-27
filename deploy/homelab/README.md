# Operação no homelab

Este diretório contém o Compose de produção e um atualizador com verificação de saúde e rollback local. Ele não cria túnel nem expõe a API na interface pública: a porta fica vinculada a `127.0.0.1:8080`.

## Preparação no servidor

1. Crie uma pasta persistente, por exemplo `/mnt/homelab/banguela-api`, e copie para ela `docker-compose.yml` e `update.sh`.
2. Crie `.env` nessa pasta com a origem HTTPS real do portfólio. Adicione apenas no cofre/servidor os IPs exatos dos proxies confiáveis e, quando já disponíveis, os dois valores do bot/chat do Telegram. Nunca versionar `.env`.
3. Garanta que o volume Docker `banguela-data` tenha espaço no disco de dados do homelab e seja incluído no backup.
4. O primeiro pull poderá exigir login no GHCR se o pacote ainda estiver privado. Guarde um token de leitura somente no cofre do servidor; não use credenciais em scripts ou no repositório.
5. Configure Cloudflare Tunnel (ou equivalente) para `http://127.0.0.1:8080`, sem abrir portas no roteador. Cadastre o hostname do portfólio em `BANGUELA_ALLOWED_ORIGINS`. Cadastre em `BANGUELA_TRUSTED_PROXIES` apenas o IP de origem pelo qual o proxy/túnel alcança a API.
6. Configure o Uptime Kuma para monitorar `/health` e alarmar pelo canal escolhido.

## Atualização e rollback

Execute `./update.sh` a partir da pasta implantada após o CI publicar `latest`. O script preserva a imagem anterior como tag local `rollback`, aplica a nova imagem e espera até 60 segundos pelo healthcheck do container. Se a nova versão ficar unhealthy, tenta restaurar a imagem anterior e retorna código diferente de zero para que o timer/supervisor sinalize falha.

Agende a chamada no mecanismo já usado pelo homelab (systemd timer ou equivalente), com diretório de trabalho fixo e log rotacionado. Não habilite frequência agressiva; uma verificação a cada poucos minutos é suficiente. Antes de atualizar automaticamente, configure alerta no supervisor e verifique o rollback manualmente.

## Dados e segredos

- SQLite e WAL ficam no volume Docker `banguela-data`; inclua o volume no backup diário existente e teste a restauração.
- Eventos e contatos expiram em 30 dias; sessões e placar após 30 minutos sem atividade.
- `BANGUELA_TELEGRAM_BOT_TOKEN`, `BANGUELA_TELEGRAM_CHAT_ID`, domínio e proxy são configuração de ambiente, não valores para commit.
- Sem as duas credenciais do Telegram, a API mantém contatos como `pendingConfiguration`; não envia nem afirma que enviou.

Este repositório não confirma acesso, configuração, publicação pública, túnel ou monitoramento do homelab. Esses passos só ficam concluídos após execução pelo operador com as credenciais e rede locais.
