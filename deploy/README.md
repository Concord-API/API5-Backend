# Deploy

Scripts da instalação do Ratio no Windows Server do cliente, com IIS como proxy reverso e troca de
versão sem tirar o sistema do ar. O processo completo, os acessos e o passo a passo de entrega
estão na [documentação do Deploy](https://github.com/Concord-API/API-5/blob/main/Docs/DevOps/deploy/README.md).

| Arquivo | Onde roda | Para que serve |
|---|---|---|
| `enviar-ratio.bat` / `.ps1` | máquina secundária | copia o instalador, a versão e os pré-requisitos para a pasta de entrada da produção e confere o hash |
| `instalar-ratio.bat` / `.ps1` | produção | instala ou atualiza a versão sem tirar o site do ar |
| `voltar-versao.bat` / `.ps1` | produção | volta para a versão anterior sem tirar o site do ar |
| `ratio-comum.ps1` | produção | funções usadas pelos dois scripts acima |
| `web.config` | produção | modelo das regras do IIS; o instalador troca `__PORTA_API__` pela porta da versão |

## Pasta de releases

Montada na máquina secundária:

```
ratio-releases\
├── enviar-ratio.bat
├── enviar-ratio.ps1
├── instalador\        instalar-ratio.*, voltar-versao.*, ratio-comum.ps1, web.config
├── pre-requisitos\    rewrite_amd64_en-US.msi, requestRouter_amd64.msi, MicrosoftEdgeEnterpriseX64.msi
└── <tag-api>\         ratio-api-*-win-x64.zip e ratio-web-*.zip, cada um com o .sha256
```

```powershell
gh release download <tag-api> -R Concord-API/API5-Backend  -p "ratio-api-*" -D ratio-releases\<tag-api>
gh release download <tag-web> -R Concord-API/API5-Frontend -p "ratio-web-*" -D ratio-releases\<tag-api>
```

Os MSIs não ficam no repositório: são baixados dos links oficiais listados na documentação do Deploy.
