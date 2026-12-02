using System.Net;
using FinWell.Application.Imports;
using FinWell.IntegrationTests.Infrastructure;
using static FinWell.IntegrationTests.AccountsAndTransactionsTests;
using static FinWell.IntegrationTests.CardsTests;

namespace FinWell.IntegrationTests;

[Collection("db")]
public class OfxImportTests(PostgresFixture fx)
{
    // OFX 1.x (SGML): leaf tags have no closing tag, as Brazilian banks export them.
    private const string BankOfx = """
        OFXHEADER:100
        DATA:OFXSGML
        VERSION:102
        ENCODING:USASCII
        CHARSET:1252

        <OFX>
        <BANKMSGSRSV1><STMTTRNRS><STMTRS><CURDEF>BRL
        <BANKTRANLIST>
        <DTSTART>20261201000000[-3:BRT]
        <STMTTRN>
        <TRNTYPE>DEBIT
        <DTPOSTED>20261201000000[-3:BRT]
        <TRNAMT>-12.50
        <FITID>6a1b-0001
        <MEMO>Padaria &amp; Café
        </STMTTRN>
        <STMTTRN>
        <TRNTYPE>DEBIT
        <DTPOSTED>20261201000000[-3:BRT]
        <TRNAMT>-12.50
        <FITID>6a1b-0002
        <MEMO>Padaria &amp; Café
        </STMTTRN>
        <STMTTRN>
        <TRNTYPE>CREDIT
        <DTPOSTED>20261202000000[-3:BRT]
        <TRNAMT>3000.00
        <FITID>6a1b-0003
        <MEMO>Transferência recebida
        </STMTTRN>
        </BANKTRANLIST>
        </STMTRS></STMTTRNRS></BANKMSGSRSV1>
        </OFX>
        """;

    // OFX 2.x (XML) credit card statement: purchases are negative, payments positive.
    private const string CardOfx = """
        <?xml version="1.0" encoding="UTF-8"?>
        <?OFX OFXHEADER="200" VERSION="211" SECURITY="NONE" OLDFILEUID="NONE" NEWFILEUID="NONE"?>
        <OFX><CREDITCARDMSGSRSV1><CCSTMTTRNRS><CCSTMTRS><CURDEF>BRL</CURDEF>
        <BANKTRANLIST>
        <STMTTRN><TRNTYPE>DEBIT</TRNTYPE><DTPOSTED>20261207</DTPOSTED><TRNAMT>-100.00</TRNAMT><FITID>cc-1</FITID><MEMO>Loja Eletro - Parcela 1/3</MEMO></STMTTRN>
        <STMTTRN><TRNTYPE>CREDIT</TRNTYPE><DTPOSTED>20261208</DTPOSTED><TRNAMT>500.00</TRNAMT><FITID>cc-2</FITID><NAME>Pagamento recebido</NAME></STMTTRN>
        </BANKTRANLIST>
        </CCSTMTRS></CCSTMTTRNRS></CREDITCARDMSGSRSV1></OFX>
        """;

    [Fact]
    public void Reader_ParsesSgmlAndXml()
    {
        var bank = OfxReader.Parse(BankOfx);
        Assert.Equal(3, bank.Count);
        Assert.Equal(new DateOnly(2026, 12, 1), bank[0].Date);
        Assert.Equal(-1250, bank[0].AmountCents);
        Assert.Equal("6a1b-0001", bank[0].FitId);
        Assert.Equal("Padaria & Café", bank[0].Description);

        var card = OfxReader.Parse(CardOfx);
        Assert.Equal([-10000L, 50000L], card.Select(t => t.AmountCents));
        Assert.Equal("Pagamento recebido", card[1].Description);
    }

    [Fact]
    public void Reader_RejectsInvalidFiles()
    {
        Assert.Throws<FinWell.Application.Common.AppException>(() => OfxReader.Parse("<OFX><STMTTRN><TRNAMT>abc<DTPOSTED>2026</STMTTRN></OFX>"));
        Assert.Empty(OfxReader.Parse("<OFX><BANKTRANLIST></BANKTRANLIST></OFX>"));
    }

    [Fact]
    public async Task BankOfx_ImportsOnce_UsingFitId()
    {
        var api = fx.NewUser();
        var acc = await CreateAccount(api, "Conta", 100000);
        var preview = await api.PostAsync("/api/v1/imports/preview", new { accountId = acc, content = BankOfx, fileName = "extrato.ofx" });
        Assert.Equal("ofx", preview.GetProperty("format").GetString());
        Assert.Equal(3, preview.GetProperty("newCount").GetInt32());
        await api.PostAsync($"/api/v1/imports/{preview.Id()}/confirm", new { });

        var again = await api.PostAsync("/api/v1/imports/preview", new { accountId = acc, content = BankOfx });
        Assert.Equal(0, again.GetProperty("newCount").GetInt32());
        Assert.Equal(3, again.GetProperty("duplicateCount").GetInt32());
    }

    [Fact]
    public async Task CardOfx_DetectsInstallments_AndKeepsSign()
    {
        var api = fx.NewUser();
        var card = await CreateCard(api);
        var acc = (await api.GetAsync($"/api/v1/cards/{card}")).GetProperty("accountId").GetGuid();
        await api.PostAsync("/api/v1/imports/preview", new { accountId = acc, content = CardOfx }, HttpStatusCode.UnprocessableEntity);
        var preview = await api.PostAsync("/api/v1/imports/preview", new { accountId = acc, content = CardOfx, statementMonth = "2027-01" });
        await api.PostAsync($"/api/v1/imports/{preview.Id()}/confirm", new { });
        var items = (await api.GetAsync("/api/v1/reconciliation")).GetProperty("items").EnumerateArray().ToArray();
        var parcel = items.Single(i => i.Cents("amountCents") == -10000);
        Assert.Equal(1, parcel.GetProperty("installmentNumber").GetInt32());
        Assert.Equal(3, parcel.GetProperty("installmentCount").GetInt32());
        Assert.Contains(items, i => i.Cents("amountCents") == 50000);
    }
}
