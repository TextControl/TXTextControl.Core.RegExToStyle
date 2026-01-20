using TXTextControl;

using var tx = new ServerTextControl();
tx.Create();

// Load some text (demo)
tx.Text = """
This document contains RegEx styled text samples.

Contact:
Jane Doe (jane.doe@acme.com)
Support: support@contoso.io

Dates:
Invoice date: 2026-01-20
Delivery date: 20.01.2026
US format date: 1/20/2026

Identifiers:
Order #A1B2C3D4E5
Ticket ID ZXCVBN12
Reference REF 99887766

Phone:
US: +1 (704) 555-0182
DE: +49 170 1234567

Banking:
IBAN (compact): DE89370400440532013000
IBAN (spaced):  DE89 3704 0044 0532 0130 00
Routing number: 021000021
Account number: 123456789012

Sensitive:
SSN: 123-45-6789

Inline code samples:
Use `tx.Selection.FormattingStyle = "InlineCode";` to style inline fragments.
""";

var formatter = new JsonRegexInlineStyleFormatter();
int applied = formatter.Apply(tx, "rules.json");

tx.Save("styled.pdf", StreamType.AdobePDF);
Console.WriteLine($"Applied {applied} inline style matches.");
