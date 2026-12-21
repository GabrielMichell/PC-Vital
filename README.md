# 🩺 PC Vital

App para Windows que **mede tudo no seu PC** — temperatura, uso de
processador e placa de vídeo, memória, discos, rede, ventoinhas,
voltagens e energia — **em linguagem simples, feito para leigos**.
Nada de textão técnico: cartões coloridos, ícones grandes e estados
fáceis de entender (🟢 bom, 🟠 atenção, 🔴 crítico).

## ⬇️ Baixar o app pronto

**[⬇️ Baixar o PC Vital para Windows 10/11 (64 bits)](https://github.com/GabrielMichell/PC-Vital/releases/latest)**

Baixou? Extraia o zip e abra o `PcVital.exe`. Não precisa instalar
nada. Ele pede permissão de administrador porque é assim que o Windows
deixa ler temperaturas, voltagens e ventoinhas.

> Como o app é novo e não tem assinatura digital paga, o Windows pode
> mostrar um aviso azul do SmartScreen. Clique em **Mais informações →
> Executar assim mesmo**.

## 📸 Como ele é

<p align="center">
  <img src="screenshots/01-inicio.png" alt="Tela inicial do PC Vital com os cartões ao vivo" width="100%">
</p>

<p align="center">
  <img src="screenshots/02-saude-discos.png" alt="Detalhes da saúde do SSD/HD" width="49%">
  <img src="screenshots/03-detalhes-cpu.png" alt="Detalhes de uso do processador por programa" width="49%">
</p>

## O que ele faz

- **🏠 Início ao vivo** — cartões de processador, temperaturas, placa de
  vídeo, memória RAM e da GPU, rede, armazenamento, saúde do SSD/HD,
  ventoinhas, energia, tempo ligado e processos, atualizando em tempo
  real. **Clique num cartão** para ver os detalhes: quais programas
  estão usando cada recurso, do maior para o menor, com ícone de cada
  programa e cores de uso (verde = baixo, vermelho = muito alto).
- **❤️ Saúde dos discos** — vida útil do SSD, setores defeituosos do HD,
  previsão de falha, horas de uso e veredito em linguagem simples:
  *saúde boa*, *atenção* ou *saúde crítica*, com alerta se um disco
  estiver em risco.
- **🌡️ Sensores** — todos os sensores do PC com busca, valor atual,
  mínimo e máximo.
- **🧩 Programas** — estilo Gerenciador de Tarefas, com ícones e
  células coloridas por intensidade de uso.
- **💽 Discos e internet** — espaço livre de cada disco e velocidade da
  rede ao vivo. Clicando num disco, ele mostra **o que está ocupando
  espaço** nele, pastas maiores primeiro.
- **📈 Gráficos** — um cartão por medida, com valor atual, estado em
  linguagem simples e a linha dos últimos minutos.
- **ℹ️ Meu PC** — suas peças em cartões: processador, placa de vídeo,
  placa-mãe, memórias, discos, internet, tela, som, dispositivos USB,
  idade de uso e um resumo geral com avisos. Botão para **copiar o
  resumo do PC** em texto.
- **📜 Histórico** — travamentos do PC, jogos/programas que fecharam
  sozinhos, tela azul, driver de vídeo que reiniciou e erros de disco
  dos últimos 30 dias, com data, hora e o porquê em linguagem simples.
- **⚙️ Configurações** — iniciar com o Windows, iniciar minimizado,
  fechar para a bandeja, tema escuro/claro, cor do app, velocidade de
  atualização, alertas de temperatura, °C/°F, relatório completo e
  exportação em planilha (CSV). Tudo fica salvo.

Se a temperatura do processador não aparecer, o próprio app mostra um
botão para instalar o driver de sensores oficial (PawnIO) com um clique.

## Requisitos

- Windows 10 ou 11, 64 bits
- Permissão de administrador (para ler os sensores)

## Código-fonte

C# / .NET 8 (Windows Forms) + LibreHardwareMonitor, em
[`src/PcVital`](src/PcVital). Para compilar:

```bash
dotnet publish -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true
```

## Créditos e licença

Feito por **Gabriel Michel** ([@GabrielMichell](https://github.com/GabrielMichell)).
Licença [MIT](LICENSE) — pode usar, estudar e modificar.
