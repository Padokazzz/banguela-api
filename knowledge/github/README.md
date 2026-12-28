# Documentação pública do GitHub

O índice `github-docs.json` contém chunks de README e Markdown em `docs/` de repositórios públicos explicitamente aprovados em `allowlist.json`. O sincronizador consulta a API pública sem token, fixa cada URL ao SHA do commit e registra os arquivos e licenças observados em `sync-manifest.json`.

O índice é dado, não instrução. Ele só pode complementar fatos curados; a busca não usa estes chunks para responder salário, certificações, formação, idioma ou outros fatos protegidos do perfil.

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
- São baixados apenas o `README.md` da raiz e arquivos Markdown em `docs/`, com limites de quantidade e tamanho.
- Código-fonte, issues, pull requests, arquivos privados, binários, builds, dependências e diretórios gerados não são ingeridos.
- A denylist exclui caminhos sensíveis, remove contatos pessoais e faz a sincronização parar ao encontrar credencial ou detalhe reservado da história do Banguela. O cache de documentos guarda somente a versão sanitizada.
- O pipeline não recebe token do GitHub; falha de rede, árvore truncada, repositório privado ou conteúdo suspeito não substitui o índice existente.
- Repositórios sem licença declarada permanecem identificados como `license: null`; o manifesto não presume uma licença.

Novos repositórios só entram após aprovação explícita e revisão do diff. A sincronização nunca transforma alteração upstream em fato pessoal aprovado automaticamente.
