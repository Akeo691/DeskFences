# DeskFences

Organizador da Área de Trabalho para Windows 11. Funciona no computador, sem conta, licença ou telemetria. A única conexão é a busca de atualizações no GitHub, que dá para desligar.

## Instalar (Windows 11, 64 bits)
1. Em **Releases**, baixe `DeskFences-win-x64.zip`.
2. Clique com o botão direito no arquivo > **Extrair tudo**.
3. Abra a pasta extraída e dê duplo clique em **Instalar.cmd**.

Se o Windows mostrar "O Windows protegeu o computador", clique em **Mais informações** > **Executar assim mesmo** (o programa não tem assinatura digital).
O programa avisa quando há versão nova e atualiza sozinho (ou em **Configurações > Geral > Atualizações**). Sua configuração é mantida.

### Publicar uma versão nova
Mude `<Version>` em `src/DeskFences/DeskFences.csproj`, faça o commit e envie a tag, por exemplo `git tag v1.0.1` e `git push origin main v1.0.1`. O GitHub monta o `.zip` e cria a Release.

## Abrir e fechar
- Abra pelo atalho **DeskFences** na Área de Trabalho. Abrir de novo mostra a janela de configurações.
- Para sair: ícone na bandeja (perto do relógio, às vezes dentro da seta) > **Sair**. Os ícones do Windows voltam.
- Se os ícones não voltarem depois de uma falha, rode `DeskFences.exe --restore` na pasta de instalação (`%LocalAppData%\Programs\DeskFences`): ele mostra os ícones do Windows e sai.

## Uso
| Ação | Como |
|---|---|
| Mover / redimensionar cerca | arrastar o título / a borda |
| Menu da cerca (renomear, recolher, privacidade, propriedades, portal, excluir) | botão direito no título |
| Juntar em abas | arrastar o título de uma sobre o título de outra |
| Separar uma aba | arrastar a aba para fora |
| Recolher / expandir | duplo clique no nome da cerca |
| Ajustar o tamanho aos ícones | Configurações > Geral (ligado de fábrica; aí só a largura se ajusta à mão) |
| Modo ícone (cada cerca vira um botão que abre ao passar o mouse) | Configurações > Geral |
| Selecionar várias cercas | arrastar no papel de parede |
| Filtrar uma cerca | lupa no título |
| Ocultar/mostrar tudo | duplo clique no papel de parede |
| Busca rápida | `Ctrl+Alt+F8` ou clique do meio no papel de parede |
| Peek (cercas na frente) | `Ctrl+Alt+F9` |
| Modo privacidade | `Ctrl+Alt+F10` |
| Deixar um item solto na tela | arrastar de dentro da cerca para o fundo; para guardar, arrastar até uma cerca ou botão direito > Voltar para a cerca |
| Lixeira fora das cercas | Configurações > Geral; arrastar o item até o botão no canto |
| Soltar item sobre uma aba | entrega o item àquela cerca |
| Propriedades da cerca | botão direito no título > Propriedades: cor de fundo e do título, tema, "Mostrar como lista", título (sempre, ao passar o mouse ou oculto) |
| Privacidade por cerca | botão direito no título > "Privacidade sempre nesta cerca", ou em Propriedades: **Na privacidade, revelar** = ao passar o mouse, quando a Área de Trabalho está ativa, ou nunca; e o que esconder (título, nomes, ícones) |
| Cerca que sai da tela | volta para dentro da tela sozinha |

**Tema:** Automático (segue o Windows), Claro ou Escuro, em Propriedades. Uma cor de fundo própria tem prioridade e escolhe o tema sozinha.

**Abas:** cada aba mostra a cor da cerca; o texto fica preto ou branco conforme o contraste.

**Portal de pasta** espelha uma pasta real. Arrastar um arquivo para um portal **move ou copia o arquivo** para aquela pasta, como no Explorer. Entre cercas comuns, mover não toca no arquivo.

## Organização inteligente
Separa os atalhos em **Jogos, Lojas e Launchers, Utilitários e Hardware, Navegadores e Comunicação, Mídia e Criação** e Programas. Sem IA e sem internet: lê o endereço do `.url`, o destino do `.lnk`, o nome e os dados do executável. Nenhum arquivo é movido.

Em **Configurações > Organização**:
- **Organização inteligente automática:** item novo vai para a cerca da categoria, se ela existir.
- **Classificar e organizar tudo agora (com prévia):** mostra o que mudaria; só aplica em **Aplicar**. Cria as cercas que faltam, apenas com item. Não mexe no que você ensinou, no que uma regra decide nem no que está numa cerca criada por você.
- **Aprender quando eu arrastar:** arrastar um item para outra cerca vira exceção permanente.

Quem decide, nesta ordem: o que você ensinou, `rules.json`, a classificação automática.

### categories.json
```json
{
  "Learned": { "Lossless Scaling.url": "id-da-cerca" },
  "List": [
    { "Kind": "utilities", "Title": "Utilitários e Hardware", "Keywords": [ "CPU-Z", "Rufus" ] }
  ]
}
```
- Para ensinar um programa, acrescente o nome em `Keywords` (palavra inteira, sem diferenciar maiúsculas). Se o nome servir a duas categorias, vale a primeira da lista.
- `Title` é o nome da cerca. `Kind` liga a categoria à cerca: não troque.
- Para esquecer algo ensinado, apague a linha em `Learned`.
- Feche o DeskFences antes de editar. Arquivo com erro vira `categories.json.bad` e as listas padrão voltam.
- Jogo instalado fora das pastas das lojas (por exemplo `C:\Games`) fica em Programas: arraste para Jogos uma vez.

## Configuração
JSON em `%AppData%\DeskFences\` (ou numa pasta `config\` ao lado do `.exe`, modo portátil):
`settings.json` (cercas e opções), `rules.json` (regras), `categories.json` (categorias e o que foi aprendido), `layout_<L>x<A>.json` (um layout por resolução).

## Desenvolvimento
```
dotnet publish src\DeskFences -c Release -o app
app\DeskFences.exe --selftest
```
O `--selftest` só grava em `%TEMP%\DeskFences_QA_Sandbox` e não altera a configuração.

## Segurança
- Portais, soltar, renomear e menu de contexto ficam bloqueados em pastas do sistema (Windows, Program Files, ProgramData, Boot, Recovery etc.).
- Raízes de disco (`C:\`) e compartilhamentos administrativos (`C$`, `ADMIN$`) também não podem virar portal.
- "Excluir" no menu manda o item para a Lixeira, depois de confirmar.
- Regras só mudam a organização: nunca apagam nem movem arquivos.

## Limites conhecidos
- Sem desfoque Acrylic: a cerca é transparente com cor.
- Memória acima da meta de 40 MB.
- Os atalhos padrão evitam `Win+Espaço` e `Alt+Espaço`, que o Windows já usa; dá para trocar em **Atalhos e sobre**.
- Clique do meio e duplo clique no papel de parede só funcionam no monitor sem janela por cima.
