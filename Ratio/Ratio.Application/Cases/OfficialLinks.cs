using Ratio.Application.Abstractions;

namespace Ratio.Application.Cases;

public static class OfficialLinks
{
    private const string TjmgNotice =
        "O site do TJMG pede um código de verificação antes de mostrar o processo.";

    private const string TjmgPjeNotice =
        "Processo do PJe do TJMG: a consulta pública do PJe não abre um processo pelo link; " +
        "cole o número no campo Processo.";

    public static CaseLink? For(string court, string? caseNumber, string? storedLink, string? storedType)
    {
        var digits = Digits(caseNumber);

        if (court == "TJSP" || digits is null)
        {
            return string.IsNullOrWhiteSpace(storedLink) ? null : new CaseLink(storedLink, storedType == "direto");
        }

        var formatted = Formatted(digits);

        return court switch
        {
            "STJ" => new CaseLink($"https://consulta-processo.web.stj.jus.br/resultados?nu={digits}", true),
            "TJRJ" => new CaseLink(
                $"https://www3.tjrj.jus.br/consultaprocessual/#/consultapublica?numProcessoCNJ={formatted}",
                true),
            "TJMG" when digits[0] == '5' => new CaseLink(
                "https://pje-consulta-publica.tjmg.jus.br/pje/ConsultaPublica/listView.seam",
                false,
                TjmgPjeNotice),
            "TJMG" => new CaseLink(
                "https://www4.tjmg.jus.br/juridico/sf/proc_resultado.jsp?tipoPesquisa=1" +
                $"&txtProcesso={digits}&comrCodigo={int.Parse(digits[16..])}&nomePessoa=&tipoPessoa=X" +
                "&naturezaProcesso=0&situacaoParte=X&codigoOAB=&tipoOAB=N&ufOAB=MG&numero=1&select=1" +
                $"&tipoConsulta=1&natureza=0&ativoBaixado=X&listaProcessos={digits}",
                true,
                TjmgNotice),
            _ => string.IsNullOrWhiteSpace(storedLink) ? null : new CaseLink(storedLink, storedType == "direto")
        };
    }

    private static string? Digits(string? caseNumber)
    {
        if (caseNumber is null)
        {
            return null;
        }

        var digits = new string(caseNumber.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 20 ? digits : null;
    }

    private static string Formatted(string digits) =>
        $"{digits[..7]}-{digits[7..9]}.{digits[9..13]}.{digits[13]}.{digits[14..16]}.{digits[16..]}";
}
