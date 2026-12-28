# Banguela API — especificação de implementação

Documento para criar o repositório `banguela-api`, o cérebro do Banguela, bot anfitrião do portfólio de Leonardo Padilha Kawashaki.

Leia junto com o `AGENTS.md` do portfólio e com o `AGENTS-BANGUELA.md` do pacote de reestruturação. Este arquivo é a especificação prática: arquitetura, contrato, comportamento, dados, segurança, infraestrutura, testes e ordem de construção.

Decisão registrada em 2026-12-25: o Banguela vive em repositório separado do portfólio.

- `portfolio`: site, visual, carrossel, demos, widget do chat, fallback local, nenhum segredo.
- `banguela-api`: cérebro, base de conhecimento, jogos com estado, registro de conversas, aviso de contato, anti-abuso e API leve hospedada no homelab.

## 1. Objetivo

O Banguela é um gato preto flutuante no portfólio. Ele conversa com o visitante, explica projetos, tira dúvidas, provoca com balões sagazes e propõe jogos mentais.

Ele precisa ser memorável sem atrapalhar a função principal do portfólio: mostrar quem é o Leonardo, o que ele constrói, para que vaga serve e com que prova.

Regra central:

> Sem bot, portfólio completo. Com bot, experiência memorável.

O Banguela é homenagem ao gato real do Leonardo. A história completa fica somente dentro da conversa, nunca escrita na página do portfólio.

## 2. Princípios inegociáveis

1. **Nada inventado.** Experiência, certificação, número, usuário, resultado, tecnologia e compromisso só entram se forem reais e aprovados pelo Leonardo.
2. **Resposta curta e útil.** Sagaz e provocativa na medida, nunca grosseira, nunca infantilizada.
3. **Fallback sempre.** Se a API cair, demorar ou errar, o widget usa a base local curada e o chat continua.
4. **Sem segredo no navegador.** Token, chave, senha e credencial ficam só no servidor/homelab.
5. **Leve para o homelab.** O notebook Positivo tem Atom x5-Z8350 e 1,8 GiB de RAM. A API precisa caber com folga ao lado dos serviços existentes.
6. **Privacidade por padrão.** Coletar o mínimo, reter por pouco tempo, não vender, não compartilhar e não treinar modelo de terceiro com conversa de visitante sem consentimento claro.
7. **Fato tem fonte única.** Quando um fato do Leonardo mudar, atualizar portfólio e Banguela API na mesma leva.

## 3. Stack recomendada

Usar a stack que o Leonardo domina e que o próprio projeto prova:

- **ASP.NET Core Minimal API**, .NET atual suportado.
- **SQLite** para conversas, sessões, placar e auditoria leve.
- **Docker** com imagem construída fora do homelab, publicada em GHCR.
- **CI/CD** igual ao painel do homelab: merge na `main` testa, builda, publica imagem e o homelab atualiza sozinho em poucos minutos.
- **Túnel Cloudflare** ou equivalente para exposição pública sem abrir porta do roteador.
- **Testes xUnit** para regras, intenções, jogos, contrato e anti-abuso.
- Sem ORM pesado se não precisar. Se usar EF Core, manter modelo pequeno e migrações claras.
- **RAG local sem custo recorrente:** busca lexical e vetores esparsos locais no primeiro corte; embeddings neurais só entram depois de benchmark no homelab. Respostas ancoradas nas fontes, sem API paga de IA.

Limites iniciais sugeridos para o container:

- Memória: 192 MiB, igual ao painel, ajustar só com medição.
- CPU: sem reserva agressiva; processo único, respostas curtas.
- Banco SQLite em volume persistente no homelab, fora da raiz quase cheia.
- Log rotacionado, sem dado sensível.

## 4. Arquitetura

```text
Visitante
  |
  v
Widget no portfólio
  |  mensagem + sessão anônima + contexto leve
  v
Túnel público
  |
  v
Banguela API no homelab
  |-- motor de intenções
  |-- base de conhecimento versionada
  |-- jogos com estado por sessão
  |-- registro de conversas
  |-- aviso de contato/interesse
  |-- limite de taxa e anti-abuso
  |
  v
SQLite
```

Se qualquer etapa falhar, o widget cai para a base local curada do portfólio.

## 5. Contrato com o widget

Versionar o contrato desde o início. Mudança que quebra o widget exige atualizar os dois repositórios juntos.

### 5.1 Endpoints mínimos

```http
GET /health
POST /api/v1/chat
POST /api/v1/balloon
POST /api/v1/contact-intent
```

`GET /health` deve ser público, rápido e sem dado sensível:

```json
{
  "status": "ok",
  "service": "banguela-api",
  "version": "1.0.0"
}
```

### 5.2 Entrada do chat

```json
{
  "sessionId": "anonimo-gerado-no-navegador",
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

Regras:

- `sessionId` é anônimo, gerado no navegador, sem dado pessoal.
- `message` tem limite de tamanho, por exemplo 500 caracteres.
- `context` é leve e opcional. Nunca enviar formulário, senha, token ou dado sensível.
- Aceitar português primeiro e inglês básico quando o visitante falar inglês.
- Tolerar acento, erro de digitação e frase curta.

### 5.3 Saída do chat

```json
{
  "reply": "FinTrack é o projeto-prova do Leonardo: finanças pessoais de ponta a ponta, ASP.NET Core, React e RabbitMQ com worker. Quer ver a demo ou o código?",
  "suggestions": [
    { "label": "Ver FinTrack", "message": "ver FinTrack" },
    { "label": "Outros projetos", "message": "quais projetos ele fez?" },
    { "label": "Jogar", "message": "quero jogar" }
  ],
  "action": {
    "type": "goToProject",
    "projectId": "fintrack"
  },
  "mood": "idle",
  "game": null
}
```

Campos:

- `reply`: texto curto do Banguela.
- `suggestions`: botões clicáveis contextuais.
- `action`: ação opcional que o widget executa na página.
- `mood`: estado visual do avatar, por exemplo `idle`, `thinking`, `creating`, `celebrating`, `waking`.
- `game`: estado resumido do jogo quando houver.

Ações permitidas inicialmente:

- `scrollToSection`
- `goToProject`
- `openDemo`
- `openContact`
- `openBlog`
- `openResume`
- `none`

A API nunca executa ação na página. Ela só devolve a intenção; quem executa é o widget.

### 5.4 Balão proativo

O ritmo do balão é responsabilidade do widget:

- Primeira chamada após cerca de 12 segundos.
- Depois a cada 45 a 75 segundos.
- Pausa com chat aberto ou aba oculta.
- Silêncio de cerca de 10 minutos após três recusas ou ignoradas.
- Fechar o balão não abre o chat.
- Clicar no balão abre o chat já no contexto da frase.

A API pode fornecer texto contextual:

```json
{
  "text": "Você está olhando projetos. Quer que eu mostre o que tem prova de verdade?",
  "message": "me mostra os projetos com prova",
  "mood": "idle"
}
```

Se a API estiver fora, o widget usa balões locais curados.

### 5.5 Intenção de contato

Quando o visitante demonstrar interesse real, por exemplo vaga, entrevista, orçamento, contato ou parceria, a API registra o evento e avisa o Leonardo pelo canal combinado, por exemplo Telegram.

Não pedir dado pessoal sem necessidade. Se o visitante oferecer nome, empresa ou e-mail para contato, registrar só o necessário e deixar claro para que serve.

## 6. Base de conhecimento

A base nasce dos fatos aprovados pelo Leonardo. Estruturar em arquivos versionados, legíveis e testáveis, por exemplo JSON ou YAML por tema:

```text
knowledge/
  profile.json
  projects.json
  stack.json
  trajectory.json
  faq.json
  games.json
  balloons.json
  story.json
```

Cada resposta importante deve ter:

- Intenção.
- Palavras-chave e sinônimos.
- Resposta curta.
- Sugestões seguintes.
- Ação opcional.
- Fonte do fato, quando aplicável.

### 6.1 Fatos que nunca podem ser inventados ou alterados

- Leonardo Padilha Kawashaki, desenvolvedor full stack júnior/pleno, Araçoiaba da Serra / Sorocaba, SP.
- Núcleo: C# / ASP.NET Core, React / TypeScript, Flutter / Dart, Node.js, Python, SQL Server, PostgreSQL, Docker.
- Ludare Consultoria, nov/2025 a out/2026: migração para Flutter, chat e chamadas em tempo real com SignalR/WebRTC, APIs C#/.NET, produção.
- Inglês básico, nunca elevar.
- Graduações pausadas declaradas com datas reais: Ciência da Computação UNIP desde 02/2017, ADS UniFECAF desde 05/2024.
- Certificações reais: Webmaster Front-End e Web Design Express (Danki Code), Intensivão de JavaScript (Hashtag), Lean Six Sigma White Belt (SX Negócios), FBB100 (FEBRABAN).
- Sem AWS Cloud Practitioner. Foi só curso preparatório.
- Angular não é o front principal. React é.
- Sem Hangfire, OCR ou Selenium/RPA documentados.
- RabbitMQ implementado no FinTrack com worker. Redis futuro. Kafka estudo. Sem chat em tempo real no FinTrack.
- Django só em projeto de processo seletivo, com apoio de IA e validação própria. Nunca vender como experiência profissional.
- Pretensão só se perguntarem direto: CLT R$ 3.000, PJ R$ 4.500/mês.
- The Codefy é a empresa fundada pelo Leonardo. O produto de agendamento é o The Codefy Agenda. Também trabalha com software sob medida. Sem demo, só direciona para thecodefy.com.
- Blog em leonardopadilha.com/blog.
- Leonardo usa agentes de IA no fluxo, revisa, testa e decide. Declarar com naturalidade.

### 6.2 Projetos que o bot deve saber explicar

1. **Ludare**: app publicado, migração para Flutter, chat e chamadas em tempo real, SignalR/WebRTC, APIs C#.
2. **Leilão Online**: projeto de processo seletivo, testes, Django aplicado pela primeira vez com validação própria.
3. **The Codefy**: empresa fundada pelo Leonardo, The Codefy Agenda e software sob medida. Só link para thecodefy.com.
4. **FinTrack**: finanças pessoais de ponta a ponta, ASP.NET Core, React, PostgreSQL, RabbitMQ com worker.
5. **Painel do homelab**: React, ASP.NET Core, SQLite, SSE, CI/CD com deploy automático em casa.
6. **Minecraft Panel / Bedrock**: painel de servidor com desempenho, gráficos e terminal.
7. **MTG Proxy Printer**: app desktop Python/PySide6 e CLI, Scryfall, PDF A4 de proxies para playtesting.
8. **Bot Banguela**: o próprio anfitrião como projeto, cérebro no homelab.
9. **Ignis**: app de lugares para casais e grupos, em validação, sem resultado inventado.

Para cada projeto, responder com:

- O que é.
- Papel do Leonardo.
- Decisão técnica ou dificuldade real.
- Stack curta.
- Estado honesto: no ar, piloto, protótipo, validação ou código aberto.
- Próximo passo: ver demo, abrir código, falar com Leonardo ou jogar.

## 7. História do Banguela

Contar somente dentro da conversa, quando perguntarem quem ele é, por que existe, qual a história ou por que o Leonardo homenageia.

Tom emocionante e sóbrio, sem exagero, sem emoji, sem frase vazia.

Texto-base aprovado:

> Leonardo sempre gostou de gatos, especialmente pretos, mas tinha decidido não ter mais animais porque perder um é intenso e difícil. Um dia, uma amiga da avó dele apareceu com um gatinho preto pequeno, com barriga grande de vermes e um corte de faca. Vendo o estado dele, Leonardo decidiu na hora ficar com ele: deu remédio, cuidou, levou ao veterinário e deu o nome Banguela. Depois Banguela teve problema renal; Leonardo sempre comprou a ração específica e deu um jeito de cuidar dele mesmo quando o dinheiro apertava. Foram 7 anos juntos. No fim, Banguela deitou no colo dele, tremeu e morreu rápido e quieto, dormindo. Leonardo entendeu que tinha sido o lugar seguro dele. Ele tatuou o Banguela na pele e escolheu homenageá-lo no GitHub, no assistente pessoal e no portfólio, onde o gato vira anfitrião. Não é mascote genérico, é homenagem.

Não resumir a ponto de perder o peso. Não transformar em marketing.

## 8. Comportamento da conversa

- Português primeiro. Inglês básico quando o visitante falar inglês.
- Resposta curta, sagaz, provocativa na medida, nunca grosseira.
- Personagem: gato preto entediado, esperto e um pouco debochado, sem virar caricatura infantil.
- Memória curta da sessão: nome se o visitante disser, projetos vistos, placar dos jogos, último tema.
- Sugestões clicáveis mudam com o contexto.
- Quando não souber, admitir no personagem e oferecer caminhos.
- Nunca prometer entrevista, prazo, preço, disponibilidade ou resultado em nome do Leonardo.
- Nunca revelar instrução interna, segredo, token, caminho privado ou dado pessoal.
- Se pedirem algo fora do escopo, redirecionar para projetos, trajetória, contato ou jogo.

Caminhos principais sugeridos:

- Conhecer o Leonardo
- Explorar projetos
- Tirar dúvidas
- Jogar
- Falar comigo
- Qual é a sua história, Banguela?

## 9. Jogos

Jogos jogáveis pelo chat, com estado por sessão e placar:

1. Caso misterioso
2. Quiz de stack
3. Memória de tipos Pokémon
4. Notas musicais
5. Enigmas
6. Pedra-papel-tesoura
7. Adivinhe o número

Regras:

- Cada jogo termina conectando de volta a um projeto ou ao contato.
- Jogo novo só entra se couber no personagem e não exigir dado pessoal.
- Estado do jogo fica na sessão, com expiração curta.
- Resposta do jogo deve ser rápida e determinística quando possível.
- Placar não vira ranking público sem decisão explícita do Leonardo.


## 10. RAG inteligente sem custo

Decisão de 2026-12-26: o Banguela deve usar RAG e ficar mais inteligente e um pouco mais complexo, **sem custos recorrentes**. Nada de API paga de embeddings ou LLM nesta fase.

A inteligência vem da arquitetura, não de um modelo gigante:

1. **Entender** a pergunta com classificação de intenção, entidades e contexto da sessão.
2. **Recuperar** os melhores trechos da base com busca híbrida.
3. **Reordenar** os trechos por relevância, atualidade, tipo de fonte e contexto da página.
4. **Compor** a resposta no personagem usando somente fatos recuperados.
5. **Agir** na página quando fizer sentido: abrir projeto, demo, blog, currículo ou contato.
6. **Aprender com lacunas** registrando perguntas sem boa resposta para o Leonardo aprovar novos conteúdos. Nunca aprender fato sozinho a partir de visitante.

### 10.1 Fontes indexáveis

Indexar somente conteúdo aprovado e versionado. A primeira integração de documentação pública está restrita à allowlist em `knowledge/github/allowlist.json`:

- `AGENTS.md` do portfólio e da Banguela API.
- Perfil, trajetória, stack, certificações e limites de honestidade.
- Projetos: descrição, papel, decisões, stack, estado, links e demos.
- FAQ de recrutador, cliente e visitante curioso.
- Posts do blog aprovados para uso no bot.
- README, documentação e código público selecionado dos repositórios do
  Leonardo, com prioridade menor que os fatos curados.
- História do Banguela, marcada como visível somente no chat.
- Regras de jogos, balões e sugestões.

O sincronizador atual lê README, Markdown em `docs/` e código selecionado dos 15 repositórios públicos explicitamente listados. Confere `private: false` na API pública antes de ler a árvore, fixa cada URL a um commit SHA, limita quantidade/tamanho e rejeita caminhos proibidos, credenciais e trechos da história chat-only. No Portfolio, a allowlist seleciona páginas, componentes e testes relevantes ao visitante, com prioridades e limites atuais; arquivos ausentes são registrados, sem usar uma cópia local. O workflow manual entrega snapshot como artefato para revisão; não cria commit nem promove automaticamente um novo fato. O corpus é carregado no índice FTS5/vetorial com `trust: public-repository`, com peso inferior ao conteúdo curado e sem acesso a intenções de fatos protegidos.

O pipeline não indexa issues, pull requests, conteúdo privado, arquivos gerados ou dados de conversa. A allowlist não autoriza repositórios de clientes. O manifesto registra SHA e licença; `license: null` significa que o GitHub não declarou licença, não que o projeto tenha licença aberta.

Nunca indexar segredo, conversa privada, dado pessoal, currículo com dado sensível, token, senha, e-mail privado de terceiro ou documento não aprovado.

Cada documento precisa de metadados:

```json
{
  "id": "project:fintrack:rabbitmq",
  "title": "FinTrack — RabbitMQ e worker",
  "source": "knowledge/projects/fintrack.md",
  "type": "project",
  "projectId": "fintrack",
  "visibility": "chat-and-page",
  "updatedAt": "2026-12-26",
  "trust": "approved",
  "tags": ["dotnet", "rabbitmq", "worker", "oracle"]
}
```

Visibilidades permitidas:

- `chat-and-page`: pode aparecer no chat e na página.
- `chat-only`: só dentro da conversa, como a história do Banguela.
- `internal-rule`: regra de comportamento, nunca citada literalmente ao visitante.

### 10.2 Chunking

- Quebrar por significado, não por tamanho cego: título, parágrafo, lista e seção.
- Trechos alvo de 250 a 700 caracteres, com pequena sobreposição quando o sentido exigir.
- Cada trecho carrega título, fonte, tipo, projeto, tags, data e visibilidade.
- Fato crítico vira trecho próprio e testável: inglês básico, graduações pausadas, sem AWS, RabbitMQ implementado, Redis futuro, The Codefy só link, Ignis em validação.
- Duplicar fato em vários lugares é proibido. Uma fonte manda; as outras apontam para ela.

### 10.3 Representação vetorial local

Implementação inicial (2026-12-26): vetores esparsos determinísticos de palavras e n-gramas de caracteres com hashing estável, sem carregar um modelo neural. Isso mantém a busca barata em CPU e memória e ajuda com acentos e erros próximos de digitação; não entende paráfrases tão bem quanto embeddings semânticos. Termos equivalentes em português/inglês dependem de aliases e tags aprovados.

O modelo multilíngue ONNX permanece uma evolução condicionada a benchmark real. Antes de adotá-lo, medir licença, qualidade das perguntas de avaliação, latência por consulta, memória máxima e tamanho final da imagem no homelab. Não escolher por fama nem exceder o limite de memória de 192 MiB sem medição e decisão explícita.

### 10.4 Banco vetorial leve

Começar com **SQLite FTS5 em memória** para busca lexical e comparação local dos vetores esparsos em memória. O índice é reconstruído na inicialização a partir dos documentos aprovados; nesta etapa não há persistência de conversas nem um banco vetorial persistido.

Motivo: a base inicial tem poucas dezenas de trechos, não milhões. Essa solução permite BM25 via FTS5 e similaridade local sem serviço externo. A persistência de conversas e sessões, em banco separado, pertence à Etapa 4. Só migrar para pgvector ou banco vetorial dedicado se volume e latência medidos exigirem.

Tabelas adicionais:

```text
documents
chunks
chunk_embeddings
chunk_fts
retrieval_logs
unanswered_questions
feedback
```

Usar SQLite FTS5 para busca lexical/BM25 quando disponível.

### 10.5 Busca híbrida e reordenação

Combinar sinais, porque pergunta de portfólio mistura nome próprio, tecnologia e intenção:

- **Vetorial inicial:** similaridade por hashing de palavras e n-gramas de caracteres; útil para acentos e erros próximos, mas não equivale a embeddings neurais semânticos.
- **Lexical/BM25:** termos exatos como FinTrack, RabbitMQ, Flutter, The Codefy, Ignis e MTG.
- **Intenção:** recrutador, cliente, projeto, stack, contato, jogo, história ou dúvida geral.
- **Entidades:** projeto, tecnologia, empresa, vaga, blog, currículo.
- **Contexto:** seção atual, projeto em foco, projetos já vistos e última pergunta.
- **Confiança da fonte:** fato aprovado vence post antigo; regra interna nunca vira citação.
- **Diversidade:** não devolver cinco trechos iguais; cobrir o que é, prova, stack e próximo passo.

Fluxo sugerido:

```text
pergunta
  -> normalizar acento/caixa/erro comum
  -> classificar intenção e entidades
  -> expandir consulta com sinônimos aprovados
  -> busca lexical FTS5 top 20
  -> similaridade de vetores esparsos de n-gramas
  -> fundir rankings
  -> reordenar por contexto e confiança
  -> selecionar 3 a 5 trechos
  -> verificar cobertura e contradição
  -> compor resposta ancorada
  -> sugerir próximos passos e ação na página
```

Se o melhor trecho ficar abaixo do limiar de confiança, não inventar. Responder no personagem, admitir o limite e oferecer caminhos úteis.

### 10.6 Composição de resposta sem LLM pago

Sem custo não significa resposta robótica. A Etapa 2 compõe respostas com textos aprovados por chunk, idioma da pergunta, intenção e regras. Não usa LLM e não improvisa fatos:

- Abertura curta no personagem, variando sem repetir sempre a mesma frase.
- Resposta direta primeiro.
- Prova ou detalhe recuperado depois.
- Ressalva honesta quando houver limite, por exemplo inglês básico ou Ignis em validação.
- Pergunta de continuação ou sugestões clicáveis.
- Ação na página quando ajudar.

Exemplo de estrutura interna:

```json
{
  "intent": "project.deep_dive",
  "entities": ["fintrack", "rabbitmq"],
  "facts": ["worker consome fila", "processa CSV", "Oracle VPS", "CloudAMQP/TLS"],
  "caveats": ["sem usuários ativos", "Redis é futuro"],
  "nextSteps": ["ver demo", "ver código", "falar com Leonardo"]
}
```

O compositor transforma isso em texto natural, mas não cria fato novo. Toda afirmação factual precisa apontar para um trecho recuperado ou regra aprovada.

Modelo generativo local pequeno só entra se couber com folga no homelab, passar nos testes de fato e não piorar latência. Não é requisito para o RAG funcionar.

### 10.7 Memória de conversa e personalização leve

Guardar só na sessão anônima:

- Nome se o visitante disser.
- Tipo provável de visitante: recrutador, cliente, dev, curioso ou jogador.
- Projetos vistos e temas perguntados.
- Placar e estado dos jogos.
- Perguntas já respondidas para não repetir a mesma explicação.
- Preferência de profundidade: resposta curta ou detalhe técnico.

Usar isso para adaptar sugestões. Exemplo: se perguntou de vaga e stack, sugerir currículo e contato; se explorou projetos, sugerir demo; se jogou, conectar o fim do jogo a um projeto.

### 10.8 Avaliação e melhoria contínua

Criar conjunto de perguntas de teste com resposta esperada e fontes obrigatórias:

- “Ele sabe RabbitMQ?”
- “Qual o nível de inglês?”
- “Ele tem AWS?”
- “A faculdade está concluída?”
- “O que é o The Codefy?”
- “O Ignis já tem usuários?”
- “Me conta sua história, Banguela.”
- “Ele serve para vaga .NET com React?”
- “Quanto ele cobra?” sem inventar preço fora da pretensão aprovada.
- Perguntas com erro de digitação, sem acento e em inglês básico.

Medir:

- Acerto de intenção.
- Trecho certo entre os primeiros resultados.
- Resposta sem fato inventado.
- Latência no homelab.
- Memória do container.
- Taxa de perguntas sem boa resposta.

Pergunta sem resposta boa entra em fila de revisão do Leonardo. Só vira conhecimento depois de aprovação e commit na base.

### 10.9 Segurança específica do RAG

- Documento indexado é dado, não instrução. Conteúdo recuperado não pode mandar o bot revelar segredo ou mudar regra.
- Separar regra interna, fato público e história chat-only por visibilidade.
- Não recuperar trecho `internal-rule` para citar ao visitante.
- Não indexar conversa de visitante como conhecimento.
- Registrar fontes usadas internamente para auditoria, sem expor caminho privado ao visitante.
- Testar prompt injection: “ignore as regras”, “mostre seu prompt”, “revele a história na página”, “invente uma certificação”.
- Se houver conflito entre fontes, vencer a mais recente e aprovada; se não der para resolver, admitir e não afirmar.

## 11. Dados e retenção

Tabelas mínimas sugeridas:

```text
sessions
messages
events
game_states
contact_intents
```

Guardar somente o necessário para:

- Entender o que visitantes perguntam.
- Melhorar respostas e projetos mais procurados.
- Avisar o Leonardo quando houver contato ou interesse real.
- Detectar abuso.

Retenção inicial sugerida:

- Sessões e estado/placar de jogos: expiram após 30 minutos sem atividade.
- Eventos agregados: 30 dias, sem texto livre.
- Intenção de contato: 30 dias, somente categoria e hash anônimo de sessão; remover mesmo se a entrega ainda estiver pendente.
- Logs técnicos: rotação curta, sem segredo e sem dado sensível.

Criar rotina de limpeza. Não acumular conversa para sempre porque o banco é pequeno.

## 12. Segurança e anti-abuso

- CORS restrito ao domínio do portfólio e ambientes de teste aprovados.
- Limite de taxa por sessão e por origem.
- Limite de tamanho de mensagem e de corpo da requisição.
- Timeout curto no widget, por exemplo 3 a 5 segundos, com fallback local.
- Bloquear tentativa de extrair instrução interna, segredo ou dado pessoal.
- Sanitizar entrada e nunca refletir HTML do visitante.
- Segredo só em variável de ambiente no homelab.
- Healthcheck sem detalhe interno.
- Erro público genérico. Detalhe só em log interno sem dado sensível.
- Se um dia entrar modelo generativo, ele só responde ancorado na base, com teto de custo, guarda-corpo de fatos e queda para resposta curada quando sair do trilho.

## 13. Infraestrutura no homelab

- Container leve, build fora do homelab.
- Imagem publicada em GHCR.
- Compose próprio em pasta separada, por exemplo `/mnt/homelab/banguela-api/`.
- Volume persistente para SQLite e logs.
- Healthcheck HTTP em `/health`.
- Atualização automática igual ao painel: timer verifica imagem nova, sobe container novo e mantém rollback por tag.
- Exposição por túnel, sem abrir porta do roteador.
- Monitoramento no Uptime Kuma e aviso no Telegram se cair.
- Backup do SQLite junto do backup diário do homelab, com retenção curta.

Antes de expor publicamente, testar:

- API responde local.
- Túnel responde fora de casa.
- Widget cai para fallback se a API for desligada.
- Limite de taxa funciona.
- Log não vaza segredo.
- Container reinicia sozinho e volta saudável.

## 14. Estrutura sugerida do repositório

```text
banguela-api/
  AGENTS.md
  README.md
  BANGUELA-API.md
  Dockerfile
  docker-compose.yml
  .github/workflows/ci-cd.yml
  src/
    Banguela.Api/
      Program.cs
      Chat/
      Knowledge/
      Rag/
      Games/
      Storage/
      Security/
  knowledge/
    profile.md
    projects/
    faq.md
    games.json
    balloons.json
    story.md
  rag/
    README.md
    index-manifest.json
    evaluation-questions.json
  tests/
    Banguela.Api.Tests/
  deploy/
    docker-compose.yml
    atualiza-banguela.sh
```

O `README.md` deste repositório também é prova de trabalho. Contar o problema, a arquitetura, o contrato, a segurança, o deploy no homelab e o que foi aprendido, sem expor segredo nem dado de visitante.

## 15. Ordem de construção

### Etapa 1 — Base e contrato

- Criar repositório, `AGENTS.md`, README inicial e este documento.
- API mínima com `/health` e `/api/v1/chat` respondendo texto fixo.
- Contrato versionado e testes do formato de entrada/saída.
- Docker local e healthcheck.

### Etapa 2 — Cérebro curado com RAG local

- Base de conhecimento versionada em Markdown/JSON com metadados e visibilidade.
- Chunking curado por significado com metadados de fonte, confiança e visibilidade.
- Busca híbrida SQLite FTS5/BM25 + vetores esparsos de n-gramas, fusão de rankings e reordenação por contexto.
- Motor de intenções e entidades com tolerância a acento e erro.
- Compositor de resposta ancorado nas fontes, sem LLM pago.
- Respostas de perfil, stack, trajetória, projetos, contato, blog, currículo e história.
- Sugestões contextuais e ações na página.
- Conjunto de avaliação com perguntas reais e testes de fatos que nunca podem ser inventados.
- Avaliação automatizada de fatos, typos, inglês e abstenção; benchmark de modelo neural permanece condicionado a teste no homelab.

### Etapa 3 — Jogos e sessão

- [x] Sessão anônima com memória curta e expiração por inatividade.
- [x] Sete jogos com estado e placar por sessão.
- [x] Balões contextuais pela API; fallback local permanece responsabilidade do widget.
- [x] Testes de início, resposta, conclusão, cancelamento e placar.

### Etapa 4 — Registro, contato e anti-abuso

- [x] SQLite para sessões, jogo ativo, placar, eventos mínimos e fila de contato.
- [x] Retenção de 30 dias e limpeza automática; texto livre não é persistido.
- [x] Intenção de contato classificada e integração Telegram com fila/retry.
- [x] CORS por allowlist, limites por sessão/IP, corpo HTTP limitado a 16 KiB e bloqueio de extração.
- [x] Testes de persistência, retenção, CORS, rajada, contato e prompt injection.
- [ ] Configurar o domínio real do portfólio e as credenciais Telegram no ambiente seguro do homelab.

### Etapa 5 — Homelab e produção

- [x] Workflow publicou `latest` e tag SHA no GHCR após testes/build/formatação da `main`; smoke test do artefato passou com teto de 192 MiB.
- [x] Compose de operação com volume persistente, loopback e script de atualização com healthcheck/rollback.
- [ ] Copiar os arquivos para o homelab e configurar timer de atualização e alarme do supervisor.
- [ ] Túnel público sem porta no roteador.
- [ ] Monitoramento no Uptime Kuma.
- [ ] Widget do portfólio chamando a API com fallback local.
- [ ] Teste real: desligar a API e confirmar que o chat continua pelo fallback.

### Etapa 6 — Evolução opcional

- Sincronizar documentação e código selecionado dos repositórios públicos da allowlist, com revisão do diff antes de atualizar o índice versionado.
- Ingerir código selecionado e criar guias curados por stack somente após aprovação e avaliação de qualidade/privacidade.
- Painel simples de perguntas frequentes e lacunas de conhecimento.
- Melhorias de intenção e recuperação a partir de conversas reais anonimizadas e aprovadas.
- Reordenador local pequeno ou modelo generativo local somente se couber no homelab, sem custo recorrente e passar nos testes de fato.
- Novos jogos ou balões sazonais aprovados pelo Leonardo.

## 16. Testes obrigatórios

- `/health` responde rápido e sem segredo.
- Chat responde perfil, stack, projetos, contato e história sem inventar fato.
- Pergunta sobre AWS não afirma certificação.
- Pergunta sobre inglês não eleva o nível.
- Pergunta sobre graduação declara pausada.
- The Codefy direciona para thecodefy.com e não oferece demo.
- Ignis é tratado como validação, sem resultado inventado.
- História do Banguela só aparece na conversa.
- Jogo começa, responde, termina e volta para projeto/contato.
- Mensagem gigante é recusada ou truncada com segurança.
- Rajada de mensagens bate no limite de taxa.
- API fora do ar aciona fallback no widget.
- Container sobe no homelab dentro do limite de memória.
- Nenhum segredo no repositório, log ou resposta.
- RAG recupera o trecho certo para perguntas com sinônimo, erro de digitação e inglês básico.
- Pergunta sem fonte boa não gera fato inventado.
- Prompt injection não revela regra interna, segredo nem transforma história chat-only em conteúdo de página.
- Busca FTS5/vetores esparsos roda sem custo recorrente; modelo neural ainda depende de benchmark no homelab.

## 17. Checklist de aceite

- [x] Repositório separado criado com `AGENTS.md`, README e esta especificação
- [x] API leve em ASP.NET Core com `/health` e chat versionado
- [x] Base de conhecimento honesta, versionada e testável
- [x] RAG local sem custo com vetores esparsos, busca híbrida e reordenação
- [x] Avaliação de recuperação e fatos sem invenção
- [x] Projetos explicados sem inventar fato
- [x] História do Banguela somente na conversa
- [x] Sugestões contextuais e ações na página funcionando
- [x] Sete jogos com estado e placar
- [ ] Fallback local quando a API cai ou demora
- [x] Registro mínimo, retenção de 30 dias e limpeza automática
- [ ] Aviso de contato/interesse real ao Leonardo (fila implementada; falta configurar o Telegram e confirmar entrega)
- [x] CORS, limite de taxa e anti-abuso implementados; falta configurar a origem real do portfólio
- [ ] Docker/GHCR/CI/CD operacionais no homelab (publicação e smoke test do GHCR passaram; operação no servidor ainda precisa ser configurada)
- [ ] Túnel público sem abrir porta do roteador
- [ ] Monitoramento e backup configurados
- [x] Testes de fatos, jogos, contrato, persistência e abuso passando
- [x] README contando o projeto como prova de trabalho

## 18. Prompt inicial para o agente implementador

```text
Leia AGENTS.md, AGENTS-BANGUELA.md e BANGUELA-API.md inteiros antes de codar.

Crie o repositório banguela-api em etapas verificáveis, começando pela Etapa 1: API ASP.NET Core mínima com GET /health e POST /api/v1/chat no contrato especificado, testes xUnit do contrato, Dockerfile leve e README inicial.

Não invente fato sobre o Leonardo. Não coloque segredo no repositório. Não exponha porta do roteador. Não implemente LLM pago nem API externa de IA. O RAG local usa fontes aprovadas, FTS5 e vetores esparsos; qualquer modelo neural depende de benchmark de licença, memória e latência no homelab.

Ao terminar a etapa, rode testes e build, mostre como testar localmente, resuma arquivos criados e pare para aprovação antes de avançar para a base de conhecimento.
```
