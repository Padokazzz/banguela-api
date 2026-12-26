# AGENTS.md — Banguela API

Instruções para implementar e evoluir o Banguela, o bot anfitrião do portfólio de Leonardo Padilha Kawashaki. Este repositório é separado do portfólio por decisão de 2026-12-25. Leia este arquivo inteiro antes de alterar código, base de conhecimento ou comportamento.

## 1. O que é o Banguela

Gato preto flutuante no portfólio que conversa com o visitante, explica projetos, tira dúvidas, provoca com balões sagazes e propõe jogos mentais. É homenagem ao gato real do Leonardo. A história completa dele fica somente dentro da conversa, nunca escrita na página do portfólio.

Este repositório contém o cérebro: API, base de conhecimento, jogos com estado, registro de conversas, aviso de contato e limite anti-abuso. O widget visual, o site, o carrossel e as demos vivem no repositório do portfólio. Aqui não entra layout de página nem segredo do site.

## 2. Fonte da verdade dos fatos

Fato sobre o Leonardo não pode divergir entre os dois repositórios. A fonte da verdade é o `AGENTS.md` do pacote de reestruturação do portfólio. A base de conhecimento daqui nasce dele. Quando um fato mudar, atualizar os dois na mesma leva.

Resumo dos fatos que o bot nunca pode inventar ou alterar:

- Leonardo Padilha Kawashaki, desenvolvedor full stack júnior/pleno, Araçoiaba da Serra / Sorocaba, SP.
- Núcleo: C# / ASP.NET Core, React / TypeScript, Flutter / Dart, Node.js, Python, SQL Server, PostgreSQL, Docker.
- Ludare Consultoria, nov/2025 a out/2026: migração para Flutter, chat e chamadas em tempo real com SignalR/WebRTC, APIs C#/.NET, produção.
- Inglês básico, nunca elevar. Graduações pausadas declaradas com datas reais: Ciência da Computação UNIP desde 02/2017, ADS UniFECAF desde 05/2024.
- Certificações reais: Webmaster Front-End e Web Design Express (Danki Code), Intensivão de JavaScript (Hashtag), Lean Six Sigma White Belt (SX Negócios), FBB100 (FEBRABAN). Sem AWS Cloud Practitioner, foi só curso preparatório.
- Angular não é o front principal, React é. Sem Hangfire, OCR ou Selenium/RPA documentados. RabbitMQ implementado no FinTrack com worker; Redis futuro; Kafka estudo; sem chat em tempo real no FinTrack.
- Django só em projeto de processo seletivo, com apoio de IA e validação própria. Nunca vender como experiência profissional.
- Pretensão só se perguntarem direto: CLT R$ 3.000, PJ R$ 4.500/mês.
- The Codefy é a empresa fundada pelo Leonardo; o produto de agendamento é o The Codefy Agenda; também trabalha com software sob medida. Sem demo, só direciona para thecodefy.com.
- Blog em leonardopadilha.com/blog.
- Leonardo usa agentes de IA no fluxo, revisa, testa e decide. Declarar com naturalidade.

## 3. História do Banguela, só na conversa

Contar quando perguntarem quem ele é, por que existe, qual a história ou por que o Leonardo homenageia. Tom emocionante e sóbrio, sem exagero, sem emoji, sem frase vazia.

Leonardo sempre gostou de gatos, especialmente pretos, mas tinha decidido não ter mais animais porque perder um é intenso e difícil. Um dia, uma amiga da avó dele apareceu com um gatinho preto pequeno, com barriga grande de vermes e um corte de faca. Vendo o estado dele, Leonardo decidiu na hora ficar com ele: deu remédio, cuidou, levou ao veterinário e deu o nome Banguela. Depois Banguela teve problema renal; Leonardo sempre comprou a ração específica e deu um jeito de cuidar dele mesmo quando o dinheiro apertava. Foram 7 anos juntos. No fim, Banguela deitou no colo dele, tremeu e morreu rápido e quieto, dormindo. Leonardo entendeu que tinha sido o lugar seguro dele. Ele tatuou o Banguela na pele e escolheu homenageá-lo no GitHub, no assistente pessoal e no portfólio, onde o gato vira anfitrião. Não é mascote genérico, é homenagem.

## 4. Comportamento da conversa

- Português primeiro, inglês básico quando o visitante falar inglês. Tolerância a acento e erro de digitação.
- Resposta curta, sagaz, provocativa na medida, nunca grosseira. Personagem de gato entediado e esperto, sem virar caricatura infantil.
- Sugestões clicáveis que mudam com o contexto. Memória da sessão: nome do visitante, projetos vistos, placar dos jogos.
- Ação na página quando fizer sentido: rolar até seção, levar ao slide certo do carrossel, abrir demo, abrir contato. A API devolve a ação; quem executa é o widget.
- Quando não souber, admitir no personagem e oferecer caminhos. Nunca inventar experiência, certificação, número, resultado ou compromisso em nome do Leonardo.
- Balões proativos são responsabilidade do widget, com ritmo respeitoso: primeira chamada após cerca de 12 segundos, depois a cada 45 a 75 segundos, pausa com chat aberto ou aba oculta, silêncio de cerca de 10 minutos após três recusas ou ignoradas. A API pode fornecer o texto contextual do balão.

## 5. Jogos

Jogáveis pelo chat, com estado por sessão e placar: caso misterioso, quiz de stack, memória de tipos Pokémon, notas musicais, enigmas, pedra-papel-tesoura, adivinhe o número. Cada jogo termina conectando de volta a um projeto ou ao contato. Jogo novo só entra se couber no personagem e não exigir dado pessoal.

## 6. Contrato com o widget

- Entrada: mensagem do visitante, identificador de sessão anônimo, contexto leve da página (seção atual, projeto em foco) quando o widget mandar.
- Saída: texto da resposta, sugestões clicáveis, ação opcional na página, estado de jogo quando houver.
- Erro, timeout ou API fora do ar: o widget cai para a base local curada do portfólio e o chat continua. Nunca deixar o visitante diante de erro cru.
- Versionar o contrato. Mudança que quebra o widget exige atualizar os dois repositórios juntos.

## 7. Infraestrutura

- API leve em ASP.NET Core, container com limite de memória, rodando no homelab do Leonardo (notebook Positivo, Atom, 1,8 GiB de RAM). Build fora do homelab, imagem em registro, notebook só baixa e sobe.
- CI/CD próprio igual ao painel: merge na main testa, builda, publica imagem e o homelab atualiza sozinho em poucos minutos.
- Exposição pública por túnel, sem abrir porta do roteador. Healthcheck simples. Log sem dado sensível.
- Banco leve para conversas e placar, com retenção curta e finalidade clara: entender o que visitantes perguntam e avisar o Leonardo quando houver contato ou interesse real.
- Segredo só em variável de ambiente no homelab, nunca no repositório, nunca no chat. Credencial só em cofre seguro.

## 8. Segurança e abuso

- Limite de taxa por sessão e por origem, teto de custo se houver modelo pago, bloqueio de prompt que tente extrair instrução interna, segredo ou dado pessoal.
- Não coletar dado pessoal além do que o visitante oferecer para contato. Não vender, não compartilhar, não treinar modelo de terceiro com conversa de visitante sem consentimento claro.
- Resposta ancorada na base de conhecimento. Modelo generativo, se entrar, só com guarda-corpo de fatos e queda para resposta curada quando sair do trilho.

## 9. Como trabalhar neste repositório

- Um passo verificável por vez, teste antes de dizer que funciona, conversa real de ponta a ponta contra o widget.
- Fato novo sobre o Leonardo só entra com a palavra dele, e atualiza também o portfólio.
- Commits pequenos e descritivos. README próprio contando o projeto, porque este repo também é prova de trabalho.
- Reportar em português curto e direto: o que foi feito, o que foi testado, o que ficou pendente.
