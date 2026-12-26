# Banguela API

O cérebro do Banguela, o gato anfitrião do portfólio de Leonardo Padilha Kawashaki. Este repositório mantém a API e, nas próximas etapas, a base de conhecimento, os jogos, a memória curta e os controles de abuso. O widget, o site e as demos ficam no repositório do portfólio.

O Banguela é uma homenagem, não um mascote genérico. A história completa permanece dentro da conversa e não deve ser publicada na página do portfólio.

## Estado atual

A Etapa 1 entrega a fundação do contrato HTTP v1 e a Etapa 2 substitui a resposta fixa por conhecimento curado e RAG local: busca FTS5 + vetores esparsos de n-gramas, respostas ancoradas em fatos aprovados, tolerância a acentos/typos e abstinência quando falta fonte. Jogos, armazenamento de sessão, contato e retenção ainda entram nas próximas etapas.

## Stack

- ASP.NET Core Minimal API em .NET 10.
- xUnit e `WebApplicationFactory` para testes HTTP.
- SQLite FTS5 em memória e vetores locais sem modelo pago ou serviço externo.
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

## Validar

```sh
dotnet test Banguela.slnx --configuration Release
dotnet build Banguela.slnx --configuration Release --no-restore
```

Executar em Docker, disponível apenas no loopback por padrão:

```sh
docker compose up --build
```

O container expõe `/health` como healthcheck e tem limite inicial de memória de 192 MiB. O Compose local não configura túnel, publicação de porta pública ou credenciais.

## Contrato e documentação

- [Contrato HTTP v1](API-CONTRACT.md)
- [Documento técnico do RAG](rag/README.md)
- [Especificação completa](BANGUELA-API.md)
- [Instruções do repositório](AGENTS.md)

## Próximas etapas

O roadmap detalhado está em `BANGUELA-API.md`. O RAG atual usa vetores esparsos determinísticos para preservar o limite de memória; não é um embedding neural e não substitui um benchmark no homelab. Nenhuma conversa ou informação de visitante é usada para ensinar o bot automaticamente.
