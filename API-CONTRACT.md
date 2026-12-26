# Contrato HTTP — v1

O caminho `/api/v1` identifica a versão do contrato consumido pelo widget. Mudanças incompatíveis exigem uma nova versão e atualização coordenada do widget.

## `GET /health`

Verificação pública, sem dependência de banco e sem informações internas:

```json
{
  "status": "ok",
  "service": "banguela-api",
  "version": "1.0.0"
}
```

## `POST /api/v1/chat`

`Content-Type: application/json`

### Entrada

```json
{
  "sessionId": "anonymous-session",
  "message": "me conta do FinTrack",
  "locale": "pt-BR",
  "context": {
    "section": "projetos",
    "projectId": "fintrack",
    "path": "/",
    "referrer": "direct"
  }
}
```

`sessionId` é obrigatório e limitado a 128 caracteres. `message` é obrigatório e limitado a 500 caracteres. `locale` e `context` são opcionais; os campos textuais do contexto têm limites individuais. A sessão deve ser anônima; não envie dados de formulário, credenciais ou outros dados sensíveis.

### Saída

```json
{
  "reply": "FinTrack é um projeto de finanças pessoais de ponta a ponta, feito com ASP.NET Core, React, PostgreSQL e RabbitMQ com worker.",
  "suggestions": [
    { "label": "Outros projetos", "message": "Quais projetos ele fez?" },
    { "label": "Falar com Leonardo", "message": "Como entro em contato?" }
  ],
  "action": {
    "type": "goToProject",
    "projectId": "fintrack"
  },
  "mood": "idle",
  "game": null
}
```

`action.type` aceita `scrollToSection`, `goToProject`, `openDemo`, `openContact`, `openBlog`, `openResume` e `none`. A API apenas descreve uma ação; o widget é responsável por executá-la.

Entrada inválida retorna `400 Bad Request` com um objeto `errors` por campo. O texto acima é um exemplo; na Etapa 2, a resposta depende das fontes aprovadas recuperadas. Quando não encontra evidência suficiente, a API admite que não sabe e oferece caminhos alternativos.
