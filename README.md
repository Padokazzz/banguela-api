# Banguela API

O cérebro do Banguela, o gato anfitrião do portfólio de Leonardo Padilha Kawashaki. Este repositório mantém a API e, nas próximas etapas, a base de conhecimento, os jogos, a memória curta e os controles de abuso. O widget, o site e as demos ficam no repositório do portfólio.

O Banguela é uma homenagem, não um mascote genérico. A história completa permanece dentro da conversa e não deve ser publicada na página do portfólio.

## Estado atual

A Etapa 1 entrega a fundação do contrato HTTP v1, `GET /health`, `POST /api/v1/chat`, testes de integração e execução local em Docker. A resposta do chat ainda é fixa: a base de conhecimento, o RAG local, os jogos e o armazenamento não estão implementados nesta etapa.

## Stack

- ASP.NET Core Minimal API em .NET 10.
- xUnit e `WebApplicationFactory` para testes HTTP.
- Docker multi-stage para publicar uma imagem enxuta.
- Sem LLM externo, serviço pago, segredo ou banco nesta etapa.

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
- [Especificação completa](BANGUELA-API.md)
- [Instruções do repositório](AGENTS.md)

## Próximas etapas

O roadmap detalhado está em `BANGUELA-API.md`. A próxima etapa depende de aprovação e adicionará conhecimento curado e RAG local, sem custo recorrente. Nenhuma conversa ou informação de visitante é usada para ensinar o bot automaticamente.
