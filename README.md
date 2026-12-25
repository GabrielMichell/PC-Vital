# <img src="logo.png" width="34" align="center" alt="Logo do PC Vital"> PC Vital — Monitor Completo do PC

Aplicativo para Windows que mede **tudo** do computador em tempo real:
temperaturas, uso de CPU/GPU, memória RAM e VRAM, discos, rede,
ventoinhas, voltagens, energia, bateria e processos.

**Por Gabriel Michel** · Licença MIT · v3.6.7

![Tela inicial do PC Vital](screenshots/01-inicio.png)

![Aba Saúde dos discos](screenshots/02-saude-dos-discos.png)

![Aba Gráficos](screenshots/03-graficos.png)

## Como usar

1. Baixe e extraia o zip.
2. Abra o `PcVital.exe` e aceite a permissão de administrador
   (necessária para ler os sensores de temperatura/ventoinha do hardware).
3. Se o SmartScreen avisar, clique em **Mais informações → Executar assim mesmo**.

Não precisa instalar nada — é um executável único, já com tudo dentro.
Windows 10/11 64 bits.

## Novidades da v3.6.7

- 🌌 **Visual novo azul-marinho**, no mesmo estilo de cores do
  **Formatou? Pronto!**: fundo e painéis em azul-marinho escuro,
  bordas discretas e acentos em ciano e roxo.
- 🧩 Plaquinhas do banner arredondadas, com fundo transparente/claro
  e o ícone com respiro dentro.
- 🎨 **42 ícones 3D novos, sem fundo branco** em todos os lugares:
  banner, abas, cartões, configurações e alertas. Só o desenho,
  sem quadrado atrás.
- ℹ️ Só mudou o visual: sensores, alertas, configurações e
  atualização automática continuam do mesmo jeito.

## Novidades da v3.6.3

- 🧰 Logo oficial da maleta vermelha, recortada sem fundo branco e em
  alta qualidade em todos os lugares: cabeçalho, ícone do programa,
  barra de tarefas e bandeja.
- 🔔 Nova aba **Alertas**, com sino: temperatura alta, disco cheio,
  disco em risco e sensor não detectado, tudo num lugar só — com
  SSD/HD identificados pelo ícone em todas as telas.
- 🌈 Banner com plaquinhas de peças de PC (mais em tela cheia),
  ícones em alta qualidade todos diferentes e alinhados, e cartões
  que crescem para preencher a janela grande.
- 🔄 O aviso de atualização agora mostra **o que mudou** na versão
  nova antes de perguntar se quer atualizar.

## Novidades da v3.5.2

- 🌈 Banner corrigido em tela cheia, cabeçalho mais alto e ícones das
  plaquinhas em todos os lugares (cartões, abas e gráficos).

## Novidades da v3.5.1

- 🌈 Banner no cabeçalho com ícones de peças de PC, subtítulo sem
  invadir o cartão do GitHub e grade das tabelas bem mais visível.

## Novidades da v3.5.0

- 🎨 Visual novo: cartão de autor com foto e @ do GitHub, abas
  arredondadas e coloridas.
- 🔄 Atualizador mais confiável, sem depender da consulta com limite
  do GitHub.

## Novidades da v3.4.4

- 🐛 Correção: o botão de reiniciar ao ativar a temperatura da CPU não
  fazia nada — agora fecha e reabre o app de verdade.
- Título dos cartões sem sobrepor o "detalhes ›".

## Novidades da v3.4.3

- 🔄 **Atualização automática**: o app confere sozinho no GitHub ao abrir
  (e a cada 6 horas) se saiu versão nova, avisa você e, se aceitar, baixa,
  atualiza e reabre já na versão nova — configurações preservadas.
  Em **Configurações → Atualizações** dá para desligar o aviso ou
  procurar atualização na hora.

## Novidades da v2.0

- **Feito para leigos**: linguagem simples, muitos ícones e cores, estados
  claros de "Saúde boa / Atenção / Saúde crítica"
- **Saúde dos discos** em cartões visuais, com explicação do que fazer
- **Meu PC**: as peças do computador em cartões fáceis de entender
- Detalhes estilo **Gerenciador de Tarefas**: colunas, ícones dos programas
  e células coloridas por intensidade de uso
- Botão para instalar o driver oficial **PawnIO** com um clique quando a
  temperatura da CPU não aparece

## O que ele mostra

- **Visão geral** — cartões clicáveis e ao vivo (clique para ver quem está usando cada recurso, com filtro e ordenação): CPU, temperatura da CPU, GPU,
  temperatura da GPU, RAM, VRAM, rede, armazenamento, ventoinhas,
  energia/bateria, tempo ligado e processos
- **Todos os sensores** — lista completa com busca, valor atual, mínimo e máximo
- **Processos** — os que mais consomem CPU e memória
- **Discos e rede** — espaço de cada disco, adaptadores, IP e tráfego
- **Saúde dos discos** — vida útil % do SSD/NVMe, desgaste, horas de uso,
  erros, setores defeituosos (S.M.A.R.T.), previsão de falha e veredito
- **Gráficos** — histórico ao vivo de uso e temperaturas
- **Sistema** — placa-mãe, BIOS, pentes de RAM, discos físicos, drivers
- Alerta de temperatura crítica, ícone na bandeja, fixar no topo,
  exportar relatório `.txt` e histórico `.csv`

## Código-fonte

C# / .NET 8 (Windows Forms), sensores via
[LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor).
Para compilar: `dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true`
