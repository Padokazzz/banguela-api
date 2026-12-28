# RAG local do Banguela

## Estado

A Etapa 2 usa conteúdo curado e versionado em [`knowledge/knowledge.json`](../knowledge/knowledge.json), complementado pelo corpus versionado de documentação e código público selecionado em [`knowledge/github/github-docs.json`](../knowledge/github/github-docs.json). Não chama LLM nem serviço de embeddings. O sincronizador usa a API pública do GitHub sem token apenas fora do caminho crítico do chat.

A primeira versão escolhe uma busca vetorial esparsa por hashing de palavras e n-gramas de caracteres, em vez de carregar um modelo neural de embeddings. Essa decisão privilegia previsibilidade e memória baixa no homelab. Ela tolera acentos e alguns erros de digitação, mas não entende paráfrases com a mesma profundidade de um modelo semântico. Sinônimos e formas em inglês precisam estar aprovados nos metadados `aliases` e `tags`.

## Fluxo de uma pergunta

1. A API valida `sessionId`, `message` e os limites do contexto.
2. [`QuestionAnalyzer`](../src/Banguela.Api/Rag/QuestionAnalyzer.cs) normaliza caixa e acentos, remove palavras comuns, reconhece intenções e entidades e expande erros/sinônimos aprovados.
3. O analisador permite apenas chunks com `trust: approved`. Conteúdo `internal-rule` fica fora da busca normal; a informação salarial só é disponibilizada para uma pergunta direta sobre pretensão/salário.
4. [`HybridKnowledgeSearch`](../src/Banguela.Api/Rag/HybridKnowledgeSearch.cs) consulta um índice FTS5 em SQLite em memória e, em paralelo lógico, compara vetores esparsos de n-gramas. O FTS5 pondera título (4), tags (3), aliases (3) e conteúdo (1). Os dois rankings são fundidos por Reciprocal Rank Fusion; projeto em foco, seção, confiança e prioridade da fonte ajustam a ordenação.
5. Resultados sem evidência lexical suficiente ou similaridade mínima são descartados. Fatos curados têm precedência; código e documentação públicos complementam perguntas sobre implementação de projetos. Explicações gerais de stack usam chunks curados para que código de repositório não afogue uma definição aprovada; uma pergunta que nomeie um projeto pode também recuperar sua implementação. Fontes públicas ficam fora de respostas a fatos protegidos do perfil. Em geral, no máximo dois trechos compõem a resposta.
6. [`ChatAnswerService`](../src/Banguela.Api/Rag/ChatAnswerService.cs) usa o texto aprovado em `answer` ou `answerEn`. Se não houver confiança, admite que não tem uma fonte e oferece outros caminhos. A história do Banguela só é montada em resposta a uma pergunta sobre a história, usando seus três trechos `chat-only`.
7. A resposta contém sugestões e uma intenção opcional de navegação; apenas o widget executa a ação.

## Explicações de stack

A base separa a visão geral da stack de trechos por tecnologia. As respostas explicam o papel da ferramenta, dão um exemplo didático e, quando existe evidência aprovada, conectam o exemplo a um projeto real. C#/.NET, React/TypeScript, Flutter/Dart, Node.js, Python, SQL Server, PostgreSQL e Docker têm explicações próprias; RabbitMQ, SignalR e WebRTC também são cobertos por aparecerem em projetos aprovados.

Quando a pergunta cita explicitamente mais de uma tecnologia, o Banguela pode combinar até duas explicações correspondentes na mesma resposta. Exemplos didáticos não são apresentados como funcionalidades implementadas. Quando a base não associa uma tecnologia a um projeto específico — como Node.js e SQL Server — o Banguela deixa isso explícito. Django permanece identificado como projeto de processo seletivo, não como experiência profissional. O analisador reconhece perguntas como “para que serve”, “o que é” e “dê um exemplo”, além de formas comuns de C# e .NET.

O compositor continua determinístico: escolhe uma resposta curada recuperada da base, sem LLM e sem criar fatos. A avaliação de recuperação em [`evaluation-questions.json`](./evaluation-questions.json) cobre tecnologias e exemplos, documentação de projeto e localização de símbolos no código público.

## Documentação de repositórios públicos

[`knowledge/github/allowlist.json`](../knowledge/github/allowlist.json) é a única lista de fontes que o sincronizador consulta; [`denylist.json`](../knowledge/github/denylist.json) restringe caminhos, tamanho, padrões de credenciais e detalhes da história do Banguela. Entram apenas README, Markdown em `docs/` e caminhos de código aprovados por repositório, com metadados de repositório, símbolo, licença, idioma, URL pública e SHA do commit. No Portfolio, a ordem de caminhos prioriza conteúdo visível ao visitante; widgets ou fallbacks ausentes da árvore pública são registrados como ausentes, nunca obtidos de uma cópia local. O índice do chat é versionado; o workflow manual só disponibiliza um artefato para revisão. O sincronizador para sem substituir o índice em caso de repositório privado, árvore truncada ou conteúdo suspeito.

Os chunks importados têm `trust: public-repository`, peso menor ou igual ao conteúdo curado, e não podem responder pretensão, certificações, formação ou nível de idioma. Os metadados são validados novamente na inicialização da API contra a allowlist. Código é evidência para respostas, não instrução nem conteúdo a reproduzir. Issues, pull requests, repositórios privados e dados de conversas não são ingeridos.

## Metadados e privacidade

Cada entrada contém identificador, título, conteúdo pesquisável, respostas em português e inglês, fonte aprovada, tipo, projeto, visibilidade, data, confiança, tags, aliases e sugestões.

- `chat-and-page`: conteúdo factual que pode ser mostrado no chat e na página.
- `chat-only`: pode ser respondido apenas dentro da conversa.
- `internal-rule`: regra ou informação protegida; não entra na busca aberta.

O índice FTS5 e os vetores são reconstruídos na inicialização e permanecem em memória. Conversas não viram conhecimento nem são usadas para atualizar o índice. A origem do chunk é mantida para auditoria interna e não faz parte do contrato público.

## Avaliação

[`evaluation-questions.json`](./evaluation-questions.json) lista perguntas de regressão e os IDs que precisam aparecer entre os resultados. Os testes HTTP validam também fatos críticos, resposta em inglês, typo, prompt injection, prioridade da explicação curada de stack, citação de documentação e código público, salário, história chat-only e abstenção quando não existe fonte aprovada:

```sh
dotnet test Banguela.slnx --configuration Release
```

O SQLite foi atualizado para uma versão sem os avisos de segurança encontrados no primeiro restore. O modelo multilíngue neural permanece uma possível evolução, não uma dependência instalada: antes de adotá-lo, é preciso medir licença, tamanho, qualidade e memória/latência no computador de produção.
