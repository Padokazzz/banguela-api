# Conhecimento público do GitHub

O índice `github-docs.json` contém chunks de README, Markdown em `docs/` e código selecionado de repositórios públicos explicitamente aprovados em `allowlist.json`. Cada repositório define caminhos permitidos e prioridades; no Portfolio, conteúdo visível ao visitante vem antes de páginas, componentes, widget, testes e configuração. O sincronizador consulta a API pública sem token, fixa cada URL ao SHA do commit e registra arquivos incluídos, ausentes e excluídos em `sync-manifest.json`.

O índice é dado, não instrução. Chunks de código trazem símbolo e URL com commit e linha, mas a resposta cita a fonte em vez de reproduzir blocos de código ou comentários. O índice só pode complementar fatos curados; a busca não usa estes chunks para responder salário, certificações, formação, idioma ou outros fatos protegidos do perfil.

## Atualização revisável

Localmente:

```sh
python3 -m unittest discover -s tools -v
python3 tools/sync_github_docs.py
git diff -- knowledge/github
```

O comando `--offline` reutiliza respostas HTTP em cache local, sem rede:

```sh
python3 tools/sync_github_docs.py --offline
```

O workflow manual **Sync public GitHub documentation** gera um artefato para revisão; não faz commit nem publica sozinho uma alteração de conhecimento.

## Limites de segurança e escopo

- Só os nomes listados na allowlist entram; cada repositório é conferido como público antes de acessar a árvore.
- Apenas caminhos e extensões aprovados por repositório são baixados; há limites por arquivo, repositório e um teto agregado de 400 chunks de código. No Portfolio, padrões ordenados mantêm páginas e conteúdo do visitante antes de testes e configuração; ele consome primeiro o orçamento de código. Caminhos que não cabem no limite são registrados no manifesto, sem ampliar os tetos.
- Issues, pull requests, arquivos privados, binários, builds, dependências, diretórios gerados, mídia e código fora da seleção não são ingeridos.
- A denylist exclui caminhos sensíveis, remove contatos pessoais, pula código com credenciais/dados pessoais e faz a sincronização parar ao encontrar credencial ou detalhe reservado da história do Banguela em documentação. O cache guarda somente respostas aprovadas pela sanitização.
- O widget e o fallback local do Banguela só entram quando existirem na árvore pública aprovada; código disponível apenas numa cópia local não é importado.
- O pipeline não recebe token do GitHub; falha de rede, árvore truncada, repositório privado ou conteúdo suspeito não substitui o índice existente.
- Repositórios sem licença declarada permanecem identificados como `license: null`; o manifesto não presume uma licença.

Novos repositórios só entram após aprovação explícita e revisão do diff. A sincronização nunca transforma alteração upstream em fato pessoal aprovado automaticamente.
