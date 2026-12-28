# Banguela API

<p align="center"><img src="docs/images/banguela.webp" alt="Banguela, gato preto anfitrião do portfólio de Leonardo Padilha Kawashaki" width="320"></p>

O cérebro do Banguela, o gato anfitrião do portfólio de Leonardo Padilha Kawashaki. Este repositório mantém a API, a base de conhecimento, os jogos e a memória curta. O widget, o site e as demos ficam no repositório do portfólio.

O Banguela é uma homenagem, não um mascote genérico. A história completa permanece dentro da conversa e não deve ser publicada na página do portfólio.

## Estado atual

As Etapas 1–4 entregam o contrato HTTP v1, RAG local, sete jogos, sessões persistentes e controles de abuso. A busca usa FTS5 + vetores esparsos de n-gramas; respostas são ancoradas em fatos aprovados e se abstêm quando falta fonte. README, documentação e código selecionado de 15 repositórios públicos explicitamente aprovados também entram no índice, fixados ao SHA e com peso menor que os fatos curados; o Portfolio usa uma seleção enxuta priorizada para conteúdo do visitante. SQLite guarda apenas metadados de intenção, estado/placar dos jogos e contatos, sem texto livre; sessões expiram após 30 minutos e eventos/contatos após 30 dias. CORS é negado por padrão, com limites por sessão e IP. A fila de aviso pelo Telegram está implementada, mas só envia após configurar as credenciais no ambiente.

## Stack

- ASP.NET Core Minimal API em .NET 10.
- xUnit e `WebApplicationFactory` para testes HTTP.
- SQLite FTS5 em memória e vetores locais sem modelo pago ou serviço externo.
- Sincronizador Python sem dependências para conhecimento público selecionado, allowlist explícita e varredura de caminhos/credenciais.
- Docker multi-stage para publicar uma imagem enxuta.
- Sem LLM externo, serviço pago ou segredo no repositório.

## Executar localmente

Requisitos: .NET 10 SDK. Para executar em container, Docker com Compose.

```sh
dotnet run --project src/Banguela.Api --urls http://localhost:8080
```

Em outro terminal:

```sh
curl --fail http://localhost:8080/health
curl --fail http://localhost:8080/api/v1/chat \
  -H 'Content-Type: application/json' \
  -d '{"sessionId":"anonymous-session","message":"oi","locale":"pt-BR"}'
```

Por padrão, o SQLite local fica em `data/banguela.db` relativo à pasta de saída da API. Configure `BANGUELA_DB_PATH` para escolher outro caminho persistente.

## Validar

```sh
python3 -m unittest discover -s tools -v
dotnet test Banguela.slnx --configuration Release
dotnet build Banguela.slnx --configuration Release --no-restore
```

Para atualizar o corpus público, rode `python3 tools/sync_github_docs.py` e revise `knowledge/github/github-docs.json` e `sync-manifest.json` antes do commit. O workflow manual de sincronização gera um artefato para revisão; ele não publica conhecimento sozinho. Veja [knowledge/github/README.md](knowledge/github/README.md) para escopo e limites.

Executar em Docker, disponível apenas no loopback por padrão:

```sh
cp .env.example .env
# Edite BANGUELA_ALLOWED_ORIGINS com a origem real do portfólio.
docker compose up --build
```

O container expõe `/health` como healthcheck, grava SQLite no volume `banguela-data` e tem limite inicial de memória de 192 MiB. O Compose local não configura túnel nem publica porta fora do loopback. Configure endereços confiáveis do proxy em `BANGUELA_TRUSTED_PROXIES`; sem isso, requisições encaminhadas compartilham o IP observado pela API.

Para habilitar avisos, configure `BANGUELA_TELEGRAM_BOT_TOKEN` e `BANGUELA_TELEGRAM_CHAT_ID` no cofre/ambiente do servidor. Não grave credenciais no repositório nem as envie no chat. Sem ambas as variáveis, a API mantém a intenção na fila por até 30 dias e responde `pendingConfiguration`.

## Contrato e documentação

- [Contrato HTTP v1](API-CONTRACT.md)
- [Documento técnico do RAG](rag/README.md)
- [Especificação completa](BANGUELA-API.md)
- [Instruções do repositório](AGENTS.md)

## Próximas etapas

O roadmap detalhado está em `BANGUELA-API.md`. O workflow já publicou `ghcr.io/padokazzz/banguela-api:latest` e a tag SHA; testes, build, formatação e smoke test da imagem sob 192 MiB passaram no GitHub Actions. Os arquivos de operação incluem healthcheck e rollback. O widget foi conectado e validado localmente; o teste de fallback com a API desligada, túnel, monitoramento e backup verificado ainda estão pendentes. Portanto, não há deploy no homelab. O RAG usa vetores esparsos determinísticos para preservar o limite de memória; não é um embedding neural e não substitui um benchmark no homelab. Nenhuma conversa ou informação de visitante é usada para ensinar o bot automaticamente.
