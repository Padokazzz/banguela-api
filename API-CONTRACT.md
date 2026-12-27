# Contrato HTTP — v1

O caminho `/api/v1` identifica a versão do contrato consumido pelo widget. Mudanças incompatíveis exigem uma nova versão e atualização coordenada do widget.

## `GET /health`

Verificação pública do processo; o endpoint não consulta o banco nem expõe informações internas:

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

`sessionId` é obrigatório e limitado a 128 caracteres. `message` é obrigatório e limitado a 500 caracteres. `locale` e `context` são opcionais; os campos textuais do contexto têm limites individuais. A sessão deve ser anônima; não envie dados de formulário, credenciais ou outros dados sensíveis. A sessão, o jogo ativo e o placar persistem em SQLite; sessões expiram após 30 minutos sem atividade. O nome voluntariamente informado fica apenas em memória e não é armazenado. Eventos guardam intenção, projeto, horário e hash da sessão, nunca o texto da mensagem; os registros são apagados após 30 dias.

O limite do corpo HTTP é 16 KiB. A API aceita até 20 requisições por sessão e 60 por endereço IP por minuto; respostas excedentes são `429 Too Many Requests` com `Retry-After`. O endereço IP encaminhado por proxy só é considerado quando o proxy consta em `BANGUELA_TRUSTED_PROXIES`. CORS é negado por padrão e aceita somente origens HTTPS/HTTP explicitamente listadas em `BANGUELA_ALLOWED_ORIGINS`.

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

Durante um jogo, `game` contém o estado resumido da rodada e o placar da sessão:

```json
{
  "id": "stack-quiz",
  "status": "active",
  "round": 2,
  "score": 1,
  "attemptsRemaining": 1,
  "scores": { "stack-quiz": 1 }
}
```

Os sete jogos disponíveis são caso misterioso, quiz de stack, memória de tipos Pokémon, notas musicais, enigmas, pedra-papel-tesoura e adivinhe o número. Pedir a lista de jogos retorna uma sugestão clicável para cada um. O jogo ativo e o placar ficam isolados por sessão anônima.

Entrada inválida retorna `400 Bad Request` com um objeto `errors` por campo. O texto acima é um exemplo; na Etapa 2, a resposta depende das fontes aprovadas recuperadas. Quando não encontra evidência suficiente, a API admite que não sabe e oferece caminhos alternativos.

## `POST /api/v1/balloon`

Recebe `sessionId` e contexto de página opcional, com os mesmos limites de sessão e contexto do chat. A resposta contém somente balões aprovados para exibição na página (`visibility: chat-and-page`); a história pessoal do Banguela, marcada como exclusiva do chat, não é elegível.

```json
{
  "sessionId": "anonymous-session",
  "context": {
    "section": "projetos",
    "projectId": "fintrack"
  }
}
```

```json
{
  "text": "FinTrack tem RabbitMQ com worker. Finalmente, uma fila com assunto.",
  "message": "Me conta do FinTrack.",
  "mood": "idle"
}
```

O widget continua responsável pelo ritmo, visibilidade, pausa e fallback local dos balões.

## `POST /api/v1/contact-intent`

O widget pode registrar interesse real sem enviar texto livre ou dados pessoais:

```json
{
  "sessionId": "anonymous-session",
  "category": "job"
}
```

`category` aceita `job`, `project`, `partnership` ou `general`. A resposta é `202 Accepted`:

```json
{
  "id": 42,
  "notificationStatus": "pendingConfiguration",
  "createdAt": "2026-12-26T18:00:00+00:00"
}
```

O endpoint deduplica a mesma categoria para a mesma sessão durante 30 minutos; assim, a detecção automática pelo chat e o envio explícito do widget não geram alertas duplicados.

Quando `BANGUELA_TELEGRAM_BOT_TOKEN` e `BANGUELA_TELEGRAM_CHAT_ID` estiverem configurados juntos, o evento entra na fila de entrega do Telegram e a resposta informa `queued`. Sem essas variáveis, informa `pendingConfiguration`: o evento fica salvo por até 30 dias, sem alegar que o aviso foi enviado. A entrega repete falhas transitórias com backoff e não inclui mensagem, nome, e-mail ou identificador de sessão no aviso.
