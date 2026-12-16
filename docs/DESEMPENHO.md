# Desempenho do Pressio em 16/12/2026

A referência é o commit `59d95a2`. A versão atual usa .NET 10 e Avalonia 12.2.2. A abertura mostra os dados locais e agenda a sincronização em prioridade baixa. O painel de correlações foi removido. As aferições e seus fatores de contexto continuam disponíveis.

## Comparação

| Variante | Abertura no simulador | Resumos por cálculo | Alocação por cálculo | PDF |
| --- | ---: | ---: | ---: | ---: |
| Original com Avalonia 12.1.6 | 1.520 ms | 43,34 µs | 152.408 B | 35,60 ms |
| Otimizada com Avalonia 12.1.6 | 499 ms | 22,69 µs | 5.568 B | 36,21 ms |
| Atual com Avalonia 12.2.2 | 503 ms | 23,29 µs | 5.568 B | 36,86 ms |
| Experimental com .NET 11.0.1 e Avalonia 12.2.2 | indisponível | 23,23 µs | 5.456 B | 36,62 ms |

A retirada da espera obrigatória explica a redução de cerca de 67% na abertura. O cálculo das correlações respondia pela maior parte das alocações dos resumos. A troca de versão do Avalonia isoladamente não mostrou ganho claro. O tempo do PDF variou entre execuções.

- Abertura em Release no simulador de iPhone 16 com iOS 26.5, sem sessão e com banco vazio. Mediana de cinco aberturas após uma de aquecimento. Cronômetro desde o início do código gerenciado até a tela com modelo associado, largura positiva e sem sobreposição inicial, verificada a cada 16 ms. O tempo total desde o toque no ícone pode ser maior.
- Resumos e PDF em Release no macOS ARM64, fora da interface. Foram usadas 100 aferições sintéticas a cada quatro horas, alternando antes e depois da medicação e variando os fatores. O cálculo inclui os dois resumos de medicação, distribuição por horário, contagem de fatores e, na referência, correlações. PDF em memória com as 30 mais recentes. Mediana de três execuções das medianas de nove lotes após aquecimento, com 2.000 cálculos ou cinco PDFs por lote. Alocação por thread no último lote.
- Rolagem automatizada no simulador com 100 registros locais, ida e volta em 120 intervalos de animação. Mediana de três execuções após aquecimento. O intervalo mediano entre callbacks passou de 16,70 para 16,71 ms e o percentil 95 de 18,40 para 18,32 ms. A memória gerenciada estimada ao fim da rolagem subiu de 19,71 para 21,12 MB, sem coleta forçada. Essa amostra não mede a memória total do processo. Os rótulos do gráfico com muitas aferições já se sobrepunham nas duas versões.
- O IPA Release passou de 14,47 para 14,55 MB e o APK Debug de 94,22 para 94,45 MB. Valores em MB decimais. A instrumentação foi feita em cópias temporárias e ficou fora dos pacotes.

## Compatibilidade

O SDK .NET 11.0.101 passou nos 102 testes e compilou o desktop em uma cópia isolada. Os workloads iOS 27.2.11039 e 27.2.11078 exigiram Xcode 27.2 e recusaram o 27.3 instalado. Para retomar a migração, usar uma combinação compatível e repetir a validação do IPA antes de alterar os projetos principais.

O IPA atual foi gerado com Xcode 26.6 e .NET 10 pelo script do AltStore. A assinatura e o perfil incorporado contêm `com.apple.developer.healthkit=true`. Após a instalação e o Refresh pelo AltStore, a verificação direta no iPhone 16 Pro Max confirmou que o Pressio manteve esse entitlement. A exportação para o Saúde não foi verificada novamente nesta versão. Os ensaios no simulador não usaram uma conta real de sincronização.
