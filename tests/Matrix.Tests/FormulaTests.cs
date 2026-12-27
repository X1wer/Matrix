// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

public class FormulaTests
{
    [Theory]
    [InlineData("=1+2*3", "7")]
    [InlineData("=(1+2)*3", "9")]
    [InlineData("=-2^2", "4")] // Excel's own order: the sign comes first.
    [InlineData("=2^3^2", "64")]
    [InlineData("=2^-1", "0.5")]
    [InlineData("=10%", "0.1")]
    [InlineData("=50%*200", "100")]
    [InlineData("=\"a\"&\"b\"&1", "ab1")]
    [InlineData("=1&2", "12")]
    [InlineData("=\"5\"+1", "6")]
    [InlineData("=\"x\"+1", "#VALUE!")]
    [InlineData("=1/0", "#DIV/0!")]
    [InlineData("=1=1", "TRUE")]
    [InlineData("=\"a\"=\"A\"", "TRUE")]
    [InlineData("=\"a\"<\"b\"", "TRUE")]
    [InlineData("=1<\"a\"", "TRUE")]
    [InlineData("=TRUE>\"z\"", "TRUE")]
    [InlineData("=1<>2", "TRUE")]
    [InlineData("=TRUE+1", "2")]
    [InlineData("=0.1+0.2=0.3", "TRUE")]
    [InlineData("=0.5-0.4-0.1", "0")]
    [InlineData("=NOSUCH(1)", "#NAME?")]
    [InlineData("=nosuchname", "#NAME?")]
    [InlineData("=\"he said \"\"hi\"\"\"", "he said \"hi\"")]
    [InlineData("=#N/A", "#N/A")]
    [InlineData("=1E3", "1000")]
    [InlineData("=.5", "0.5")]
    [InlineData("={1,2;3,4}", "{1,2;3,4}")]
    [InlineData("={1,2,3}*2", "{2,4,6}")]
    [InlineData("={1,2,3}+{10;20}", "{11,12,13;21,22,23}")]
    [InlineData("=SUM({1,2,3}*{4,5,6})", "32")]
    [InlineData("=+5", "5")]
    [InlineData("=--\"3\"", "3")]
    public void Operators(string formula, string expected) => Assert.Equal(expected, new Calc().Run(formula));

    private static Calc Sample() => new Calc().Fill("A1", "Name|Kind|Qty|Price|Day/Apple|fruit|10|2.5|2026-01-05/Pear|fruit|4|3|2026-02-10/Carrot|vegetable|7|1.2|2026-02-20/Potato|vegetable|25|0.8|2026-03-01/Plum|fruit||4|2026-03-15");

    [Theory]
    [InlineData("=SUM(C2:C6)", "46")]
    [InlineData("=SUM(C:C)", "46")]
    [InlineData("=SUM(C2:C6,100)", "146")]
    [InlineData("=AVERAGE(C2:C6)", "11.5")]
    [InlineData("=COUNT(C1:C6)", "4")]
    [InlineData("=COUNTA(A1:C6)", "17")]
    [InlineData("=COUNTBLANK(C1:C6)", "1")]
    [InlineData("=MAX(C2:C6)", "25")]
    [InlineData("=MIN(C2:C6)", "4")]
    [InlineData("=SUMPRODUCT(C2:C6,D2:D6)", "65.4")]
    [InlineData("=SUMIF(B2:B6,\"fruit\",C2:C6)", "14")]
    [InlineData("=SUMIF(C2:C6,\">6\")", "42")]
    [InlineData("=SUMIFS(C2:C6,B2:B6,\"vegetable\",D2:D6,\"<1\")", "25")]
    [InlineData("=COUNTIF(A2:A6,\"P*\")", "3")]
    [InlineData("=COUNTIF(A2:A6,\"?e*\")", "1")]
    [InlineData("=COUNTIF(C2:C6,\"\")", "1")]
    [InlineData("=COUNTIF(C2:C6,\"<>\")", "4")]
    [InlineData("=COUNTIFS(B2:B6,\"fruit\",D2:D6,\">=3\")", "2")]
    [InlineData("=AVERAGEIF(B2:B6,\"fruit\",D2:D6)", "3.16666666667")]
    [InlineData("=AVERAGEIFS(D2:D6,B2:B6,\"vegetable\")", "1")]
    [InlineData("=MAXIFS(D2:D6,B2:B6,\"fruit\")", "4")]
    [InlineData("=MINIFS(D2:D6,B2:B6,\"fruit\")", "2.5")]
    [InlineData("=VLOOKUP(\"carrot\",A2:D6,3,FALSE)", "7")]
    [InlineData("=VLOOKUP(\"nothing\",A2:D6,3,FALSE)", "#N/A")]
    [InlineData("=VLOOKUP(\"Pear\",A2:D6,9,0)", "#REF!")]
    [InlineData("=HLOOKUP(\"Price\",A1:D6,3,FALSE)", "3")]
    [InlineData("=INDEX(A2:D6,2,4)", "3")]
    [InlineData("=INDEX(A2:D6,2,0)", "{Pear,fruit,4,3}")]
    [InlineData("=MATCH(\"Potato\",A2:A6,0)", "4")]
    [InlineData("=INDEX(D2:D6,MATCH(\"Plum\",A2:A6,0))", "4")]
    [InlineData("=XLOOKUP(\"Pear\",A2:A6,D2:D6)", "3")]
    [InlineData("=XLOOKUP(\"Fig\",A2:A6,D2:D6,\"none\")", "none")]
    [InlineData("=XLOOKUP(\"Pear\",A2:A6,B2:D6)", "{fruit,4,3}")]
    [InlineData("=XMATCH(3,D2:D6)", "2")]
    [InlineData("=LOOKUP(2,{1,2,3},{\"a\",\"b\",\"c\"})", "b")]
    [InlineData("=OFFSET(A1,2,3)", "3")]
    [InlineData("=SUM(OFFSET(C1,1,0,3,1))", "21")]
    [InlineData("=INDIRECT(\"C\"&2)", "10")]
    [InlineData("=ROWS(A1:D6)", "6")]
    [InlineData("=COLUMNS(A1:D6)", "4")]
    [InlineData("=ROW(B7)", "7")]
    [InlineData("=COLUMN(C1)", "3")]
    [InlineData("=ADDRESS(3,2)", "$B$3")]
    [InlineData("=ADDRESS(3,2,4)", "B3")]
    [InlineData("=CHOOSE(2,\"a\",\"b\")", "b")]
    [InlineData("=TRANSPOSE(A2:B3)", "{Apple,Pear;fruit,fruit}")]
    [InlineData("=FILTER(A2:A6,B2:B6=\"vegetable\")", "{Carrot;Potato}")]
    [InlineData("=FILTER(A2:A6,B2:B6=\"x\",\"none\")", "none")]
    [InlineData("=FILTER(A2:A6,B2:B6=\"x\")", "#CALC!")]
    [InlineData("=SORT(A2:A6)", "{Apple;Carrot;Pear;Plum;Potato}")]
    [InlineData("=SORT(D2:D6,1,-1)", "{4;3;2.5;1.2;0.8}")]
    [InlineData("=SORTBY(A2:A6,D2:D6)", "{Potato;Carrot;Apple;Pear;Plum}")]
    [InlineData("=UNIQUE(B2:B6)", "{fruit;vegetable}")]
    [InlineData("=SEQUENCE(2,3)", "{1,2,3;4,5,6}")]
    [InlineData("=SEQUENCE(3,1,10,5)", "{10;15;20}")]
    [InlineData("=TEXTJOIN(\", \",TRUE,A2:A4)", "Apple, Pear, Carrot")]
    [InlineData("=LARGE(D2:D6,2)", "3")]
    [InlineData("=SMALL(D2:D6,1)", "0.8")]
    [InlineData("=RANK(3,D2:D6)", "2")]
    [InlineData("=RANK.AVG(3,D2:D6)", "2")]
    [InlineData("=MEDIAN(D2:D6)", "2.5")]
    [InlineData("=SUBTOTAL(9,C2:C6)", "46")]
    [InlineData("=AGGREGATE(9,6,C2:C6)", "46")]
    [InlineData("=DSUM(A1:D6,\"Qty\",H1:H2)", "46")]
    [InlineData("=SUM(C2:C6 C3:D4)", "11")]
    [InlineData("=SUM((C2,C4))", "17")]
    [InlineData("=VSTACK(A2:A3,\"x\")", "{Apple;Pear;x}")]
    [InlineData("=HSTACK(1,2)", "{1,2}")]
    [InlineData("=TAKE(A2:A6,2)", "{Apple;Pear}")]
    [InlineData("=DROP(A2:A6,3)", "{Potato;Plum}")]
    [InlineData("=TOCOL(A2:B3)", "{Apple;fruit;Pear;fruit}")]
    [InlineData("=LET(x,5,y,x*2,x+y)", "15")]
    [InlineData("=LAMBDA(a,b,a*b)(3,4)", "12")]
    [InlineData("=MAP({1,2,3},LAMBDA(x,x^2))", "{1,4,9}")]
    [InlineData("=REDUCE(0,{1,2,3},LAMBDA(a,b,a+b))", "6")]
    [InlineData("=SCAN(0,{1,2,3},LAMBDA(a,b,a+b))", "{1,3,6}")]
    [InlineData("=BYROW({1,2;3,4},LAMBDA(r,SUM(r)))", "{3;7}")]
    [InlineData("=MAKEARRAY(2,2,LAMBDA(r,c,r*c))", "{1,2;2,4}")]
    [InlineData("=ISBLANK(C6)", "TRUE")]
    [InlineData("=C6=0", "TRUE")]
    [InlineData("=C6=\"\"", "TRUE")]
    [InlineData("=C6", "0")]
    [InlineData("=C6&\"\"", "")]
    [InlineData("=FREQUENCY(D2:D6,{1,3})", "{1;3;1}")]
    public void Tables(string formula, string expected) => Assert.Equal(expected, Sample().Run(formula));

    [Theory]
    [InlineData("=IF(1>2,\"a\",\"b\")", "b")]
    [InlineData("=IF(1>2,\"a\")", "FALSE")]
    [InlineData("=IFERROR(1/0,\"x\")", "x")]
    [InlineData("=IFNA(NA(),\"x\")", "x")]
    [InlineData("=IFNA(1/0,\"x\")", "#DIV/0!")]
    [InlineData("=AND(TRUE,1,\"true\")", "TRUE")]
    [InlineData("=OR(FALSE,0)", "FALSE")]
    [InlineData("=XOR(TRUE,TRUE,TRUE)", "TRUE")]
    [InlineData("=NOT(0)", "TRUE")]
    [InlineData("=IFS(FALSE,1,TRUE,2)", "2")]
    [InlineData("=SWITCH(3,1,\"a\",3,\"c\",\"other\")", "c")]
    [InlineData("=SWITCH(9,1,\"a\",\"other\")", "other")]
    [InlineData("=ISNUMBER(\"1\")", "FALSE")]
    [InlineData("=ISTEXT(\"1\")", "TRUE")]
    [InlineData("=ISERROR(1/0)", "TRUE")]
    [InlineData("=ISERR(NA())", "FALSE")]
    [InlineData("=ISEVEN(4)", "TRUE")]
    [InlineData("=ISODD(4)", "FALSE")]
    [InlineData("=ERROR.TYPE(1/0)", "2")]
    [InlineData("=TYPE(\"a\")", "2")]
    [InlineData("=N(TRUE)", "1")]
    [InlineData("=T(5)", "")]
    public void Logic(string formula, string expected) => Assert.Equal(expected, new Calc().Run(formula));

    [Theory]
    [InlineData("=ROUND(2.5,0)", "3")]
    [InlineData("=ROUND(-2.5,0)", "-3")]
    [InlineData("=ROUND(1.005,2)", "1.01")]
    [InlineData("=ROUND(1234.5,-2)", "1200")]
    [InlineData("=ROUNDUP(2.1,0)", "3")]
    [InlineData("=ROUNDDOWN(-2.9,0)", "-2")]
    [InlineData("=INT(-2.1)", "-3")]
    [InlineData("=TRUNC(-2.9)", "-2")]
    [InlineData("=MOD(-3,2)", "1")]
    [InlineData("=MOD(3,-2)", "-1")]
    [InlineData("=MOD(5,0)", "#DIV/0!")]
    [InlineData("=QUOTIENT(-7,2)", "-3")]
    [InlineData("=CEILING(2.1,0.5)", "2.5")]
    [InlineData("=CEILING(-2.1,-1)", "-3")]
    [InlineData("=CEILING(-2.1,1)", "-2")]
    [InlineData("=FLOOR(2.9,1)", "2")]
    [InlineData("=FLOOR(-2.9,1)", "-3")]
    [InlineData("=CEILING.MATH(-5.5)", "-5")]
    [InlineData("=CEILING.MATH(-5.5,1,1)", "-6")]
    [InlineData("=FLOOR.MATH(-5.5)", "-6")]
    [InlineData("=FLOOR.MATH(-5.5,1,1)", "-5")]
    [InlineData("=MROUND(10,3)", "9")]
    [InlineData("=EVEN(1.5)", "2")]
    [InlineData("=ODD(-2)", "-3")]
    [InlineData("=SQRT(16)", "4")]
    [InlineData("=SQRT(-1)", "#NUM!")]
    [InlineData("=POWER(2,10)", "1024")]
    [InlineData("=EXP(1)", "2.71828182846")]
    [InlineData("=LN(10)", "2.30258509299")]
    [InlineData("=LOG(8,2)", "3")]
    [InlineData("=LOG10(1000)", "3")]
    [InlineData("=PI()", "3.14159265359")]
    [InlineData("=SIN(PI()/2)", "1")]
    [InlineData("=ATAN2(1,1)", "0.785398163397")]
    [InlineData("=DEGREES(PI())", "180")]
    [InlineData("=FACT(5)", "120")]
    [InlineData("=FACTDOUBLE(7)", "105")]
    [InlineData("=COMBIN(8,2)", "28")]
    [InlineData("=COMBINA(4,3)", "20")]
    [InlineData("=PERMUT(100,3)", "970200")]
    [InlineData("=MULTINOMIAL(2,3,4)", "1260")]
    [InlineData("=GCD(24,36)", "12")]
    [InlineData("=LCM(5,2)", "10")]
    [InlineData("=SIGN(-5)", "-1")]
    [InlineData("=ABS(-5)", "5")]
    [InlineData("=PRODUCT(2,3,4)", "24")]
    [InlineData("=SUMSQ(3,4)", "25")]
    [InlineData("=SUMXMY2({2,3},{6,5})", "20")]
    [InlineData("=SUMX2MY2({2,3},{6,5})", "-48")]
    [InlineData("=SERIESSUM(2,0,1,{1,1,1})", "7")]
    [InlineData("=ROMAN(499)", "CDXCIX")]
    [InlineData("=ARABIC(\"LVII\")", "57")]
    [InlineData("=BASE(7,2)", "111")]
    [InlineData("=BASE(100,16,4)", "0064")]
    [InlineData("=DECIMAL(\"FF\",16)", "255")]
    [InlineData("=MDETERM({1,2;3,4})", "-2")]
    [InlineData("=MMULT({1,2;3,4},{5;6})", "{17;39}")]
    [InlineData("=MINVERSE({4,0;0,2})", "{0.25,0;0,0.5}")]
    [InlineData("=MUNIT(2)", "{1,0;0,1}")]
    [InlineData("=DEC2BIN(9,4)", "1001")]
    [InlineData("=DEC2HEX(-1)", "FFFFFFFFFF")]
    [InlineData("=HEX2DEC(\"A5\")", "165")]
    [InlineData("=BIN2DEC(\"1100100\")", "100")]
    [InlineData("=BIN2DEC(\"1111111111\")", "-1")]
    [InlineData("=OCT2HEX(100,4)", "0040")]
    [InlineData("=BITAND(13,25)", "9")]
    [InlineData("=BITXOR(5,3)", "6")]
    [InlineData("=BITLSHIFT(4,2)", "16")]
    [InlineData("=CONVERT(1,\"lbm\",\"kg\")", "0.45359237")]
    [InlineData("=CONVERT(68,\"F\",\"C\")", "20")]
    [InlineData("=CONVERT(1,\"km\",\"m\")", "1000")]
    [InlineData("=CONVERT(1,\"m\",\"s\")", "#N/A")]
    [InlineData("=DELTA(5,5)", "1")]
    [InlineData("=GESTEP(5,4)", "1")]
    [InlineData("=ERF(1)", "0.84270079295")]
    [InlineData("=ERFC(1)", "0.15729920705")]
    public void Maths(string formula, string expected) => Assert.Equal(expected, new Calc().Run(formula));

    [Theory]
    [InlineData("=LEFT(\"abcdef\",2)", "ab")]
    [InlineData("=RIGHT(\"abcdef\",2)", "ef")]
    [InlineData("=MID(\"abcdef\",2,3)", "bcd")]
    [InlineData("=LEN(\"árvíz\")", "5")]
    [InlineData("=UPPER(\"árvíz\")", "ÁRVÍZ")]
    [InlineData("=LOWER(\"ÁRVÍZ\")", "árvíz")]
    [InlineData("=PROPER(\"this is a TITLE 2nd\")", "This Is A Title 2Nd")]
    [InlineData("=TRIM(\"  a   b  \")", "a b")]
    [InlineData("=CONCATENATE(\"a\",1,TRUE)", "a1TRUE")]
    [InlineData("=CONCAT({\"a\",\"b\"},\"c\")", "abc")]
    [InlineData("=SUBSTITUTE(\"a-b-c\",\"-\",\"+\")", "a+b+c")]
    [InlineData("=SUBSTITUTE(\"a-b-c\",\"-\",\"+\",2)", "a-b+c")]
    [InlineData("=REPLACE(\"abcdefghijk\",6,5,\"*\")", "abcde*k")]
    [InlineData("=FIND(\"b\",\"abcb\")", "2")]
    [InlineData("=FIND(\"B\",\"abcb\")", "#VALUE!")]
    [InlineData("=SEARCH(\"B\",\"abcb\",3)", "4")]
    [InlineData("=SEARCH(\"c?e\",\"abcde\")", "3")]
    [InlineData("=REPT(\"ab\",3)", "ababab")]
    [InlineData("=EXACT(\"a\",\"A\")", "FALSE")]
    [InlineData("=CHAR(65)", "A")]
    [InlineData("=CODE(\"A\")", "65")]
    [InlineData("=UNICHAR(337)", "ő")]
    [InlineData("=UNICODE(\"ő\")", "337")]
    [InlineData("=VALUE(\"1,234.5\")", "1234.5")]
    [InlineData("=VALUE(\"10%\")", "0.1")]
    [InlineData("=NUMBERVALUE(\"2.500,27\",\",\",\".\")", "2500.27")]
    [InlineData("=TEXT(1234.567,\"#,##0.00\")", "1,234.57")]
    [InlineData("=TEXT(0.256,\"0.0%\")", "25.6%")]
    [InlineData("=TEXT(DATE(2026,12,22),\"yyyy-mm-dd\")", "2026-12-22")]
    [InlineData("=TEXT(DATE(2026,12,22),\"dddd\")", "Tuesday")]
    [InlineData("=TEXT(5,\"000\")", "005")]
    [InlineData("=FIXED(1234.567,1)", "1,234.6")]
    [InlineData("=FIXED(1234.567,1,TRUE)", "1234.6")]
    [InlineData("=TEXTBEFORE(\"a-b-c\",\"-\")", "a")]
    [InlineData("=TEXTAFTER(\"a-b-c\",\"-\",-1)", "c")]
    [InlineData("=TEXTSPLIT(\"a,b;c,d\",\",\",\";\")", "{a,b;c,d}")]
    [InlineData("=CLEAN(\"a\"&CHAR(7)&\"b\")", "ab")]
    [InlineData("=VALUETOTEXT(5)", "5")]
    public void Texts(string formula, string expected) => Assert.Equal(expected, new Calc().Run(formula));

    [Theory]
    [InlineData("=DATE(2026,12,22)", "46378")]
    [InlineData("=DATE(2026,14,1)", "46419")]
    [InlineData("=DATE(1900,2,29)", "60")]
    [InlineData("=DATE(1900,3,1)", "61")]
    [InlineData("=YEAR(46378)", "2026")]
    [InlineData("=MONTH(46378)", "12")]
    [InlineData("=DAY(46378)", "22")]
    [InlineData("=WEEKDAY(46378)", "3")]
    [InlineData("=WEEKDAY(46378,2)", "2")]
    [InlineData("=WEEKNUM(46378)", "52")]
    [InlineData("=ISOWEEKNUM(46378)", "52")]
    [InlineData("=ISOWEEKNUM(DATE(2027,1,1))", "53")]
    [InlineData("=TODAY()", "46378")]
    [InlineData("=HOUR(NOW())", "14")]
    [InlineData("=MINUTE(NOW())", "30")]
    [InlineData("=TIME(12,0,0)", "0.5")]
    [InlineData("=HOUR(0.75)", "18")]
    [InlineData("=EDATE(DATE(2026,1,31),1)", "46081")]
    [InlineData("=EOMONTH(DATE(2026,1,15),0)", "46053")]
    [InlineData("=DAYS(DATE(2026,12,31),DATE(2026,12,22))", "9")]
    [InlineData("=DAYS360(DATE(2026,1,30),DATE(2026,2,1))", "1")]
    [InlineData("=DATEDIF(DATE(2000,5,20),DATE(2026,12,22),\"y\")", "26")]
    [InlineData("=DATEDIF(DATE(2000,5,20),DATE(2026,12,22),\"ym\")", "7")]
    [InlineData("=DATEDIF(DATE(2000,5,20),DATE(2026,12,22),\"md\")", "2")]
    [InlineData("=NETWORKDAYS(DATE(2026,12,21),DATE(2026,12,31))", "9")]
    [InlineData("=NETWORKDAYS(DATE(2026,12,21),DATE(2026,12,31),DATE(2026,12,25))", "8")]
    [InlineData("=NETWORKDAYS.INTL(DATE(2026,12,21),DATE(2026,12,31),\"0000001\")", "10")]
    [InlineData("=WORKDAY(DATE(2026,12,22),5)", "46385")]
    [InlineData("=YEARFRAC(DATE(2026,1,1),DATE(2026,7,1))", "0.5")]
    [InlineData("=DATEVALUE(\"12/22/2026\")", "46378")]
    [InlineData("=TIMEVALUE(\"6:00 PM\")", "0.75")]
    public void Dates(string formula, string expected) => Assert.Equal(expected, new Calc().Run(formula));

    // The values are the examples of Excel's documentation, or worked out from the definition.
    [Theory]
    [InlineData("=STDEV.S({1345,1301,1368,1322,1310,1370,1318,1350,1303,1299})", "27.4639157198")]
    [InlineData("=STDEV.P({1345,1301,1368,1322,1310,1370,1318,1350,1303,1299})", "26.0545581425")]
    [InlineData("=VAR.S({1345,1301,1368,1322,1310,1370,1318,1350,1303,1299})", "754.266666667")]
    [InlineData("=CORREL({3,2,4,5,6},{9,7,12,15,17})", "0.997054485502")]
    [InlineData("=SLOPE({2,3,9,1,8,7,5},{6,5,11,7,5,4,4})", "0.305555555556")]
    [InlineData("=INTERCEPT({2,3,9,1,8},{6,5,11,7,5})", "0.0483870967742")]
    [InlineData("=FORECAST(30,{6,7,9,15,21},{20,28,31,38,40})", "10.6072530864")]
    [InlineData("=PERCENTILE.INC({1,2,3,4},0.3)", "1.9")]
    [InlineData("=PERCENTILE.EXC({6,7,15,36,39,40,41,42,43,47,49},0.25)", "15")]
    [InlineData("=QUARTILE.INC({1,2,4,7,8,9,10,12},1)", "3.5")]
    [InlineData("=MODE.SNGL({5.6,4,4,3,2,4})", "4")]
    [InlineData("=GEOMEAN({4,5,8,7,11,4,3})", "5.47698696966")]
    [InlineData("=HARMEAN({4,5,8,7,11,4,3})", "5.02837596206")]
    [InlineData("=AVEDEV({4,5,6,7,5,4,3})", "1.02040816327")]
    [InlineData("=DEVSQ({4,5,8,7,11,4,3})", "48")]
    [InlineData("=KURT({3,4,5,2,3,4,5,6,4,7})", "-0.151799637208")]
    [InlineData("=SKEW({3,4,5,2,3,4,5,6,4,7})", "0.359543071407")]
    [InlineData("=TRIMMEAN({4,5,6,7,2,3,4,5,1,2,3},0.2)", "3.77777777778")]
    [InlineData("=NORM.DIST(42,40,1.5,TRUE)", "0.908788780274")]
    [InlineData("=NORM.DIST(42,40,1.5,FALSE)", "0.109340049784")]
    [InlineData("=NORM.S.INV(0.9)", "1.28155156554")]
    [InlineData("=NORM.INV(0.908789,40,1.5)", "42.0000020096")]
    [InlineData("=BINOM.DIST(6,10,0.5,FALSE)", "0.205078125")]
    [InlineData("=POISSON.DIST(2,5,TRUE)", "0.124652019483")]
    [InlineData("=T.DIST.2T(1.959999998,60)", "0.0546449299759")]
    [InlineData("=T.INV.2T(0.05,10)", "2.22813885199")]
    [InlineData("=CHISQ.DIST.RT(18.307,10)", "0.0500005890914")]
    [InlineData("=F.DIST.RT(15.2069,6,4)", "0.00999995699724")]
    [InlineData("=GAMMALN(4)", "1.79175946923")]
    [InlineData("=BETA.DIST(2,8,10,TRUE,1,3)", "0.685470581055")]
    [InlineData("=WEIBULL.DIST(105,20,100,TRUE)", "0.929581390069")]
    [InlineData("=EXPON.DIST(0.2,10,TRUE)", "0.864664716763")]
    [InlineData("=HYPGEOM.DIST(1,4,8,20,FALSE)", "0.363261093911")]
    [InlineData("=CONFIDENCE.NORM(0.05,2.5,50)", "0.692951912175")]
    [InlineData("=STANDARDIZE(42,40,1.5)", "1.33333333333")]
    [InlineData("=LINEST({1;9;5;7},{0;4;2;3})", "{2,1}")]
    [InlineData("=GROWTH({1;2;4},{1;2;3},4)", "8")]
    [InlineData("=TREND({1;2;3},{1;2;3},{4;5})", "{4;5}")]
    [InlineData("=PERCENTRANK.INC({13,12,11,8,4,3,2,1,1,1},2)", "0.333")]
    public void Statistics(string formula, string expected) => Assert.Equal(expected, new Calc().Run(formula));

    [Theory]
    [InlineData("=PMT(8%/12,10,10000)", "-1037.03208935")]
    [InlineData("=PMT(0,10,1000)", "-100")]
    [InlineData("=PV(8%/12,12*20,500)", "-59777.1458512")]
    [InlineData("=FV(6%/12,10,-200,-500,1)", "2581.40337406")]
    [InlineData("=NPER(12%/12,-100,-1000,10000,1)", "59.6738656743")]
    [InlineData("=RATE(48,-200,8000)", "0.00770147248820")]
    [InlineData("=IPMT(10%/12,1,36,8000)", "-66.6666666667")]
    [InlineData("=PPMT(10%/12,1,24,2000)", "-75.6231860083")]
    [InlineData("=CUMIPMT(9%/12,30*12,125000,13,24,0)", "-11135.2321307")]
    [InlineData("=CUMPRINC(9%/12,30*12,125000,13,24,0)", "-934.107123421")]
    [InlineData("=NPV(10%,-10000,3000,4200,6800)", "1188.44341234")]
    [InlineData("=IRR({-70000,12000,15000,18000,21000,26000})", "0.0866309480365")]
    [InlineData("=MIRR({-120000,39000,30000,21000,37000,46000},10%,12%)", "0.126094130366")]
    [InlineData("=SLN(30000,7500,10)", "2250")]
    [InlineData("=SYD(30000,7500,10,1)", "4090.90909091")]
    [InlineData("=DB(1000000,100000,6,1,7)", "186083.333333")]
    [InlineData("=DDB(2400,300,10,1)", "480")]
    [InlineData("=VDB(2400,300,10,0,1)", "480")]
    [InlineData("=EFFECT(5.25%,4)", "0.0535426673707")]
    [InlineData("=NOMINAL(5.3543%,4)", "0.0525003198759")]
    [InlineData("=RRI(96,10000,11000)", "0.000993307380012")]
    [InlineData("=PDURATION(2.5%,2000,2200)", "3.85986616262")]
    [InlineData("=XNPV(9%,{-10000,2750,4250,3250,2750},{39448,39508,39751,39859,39904})", "2086.64760203")]
    [InlineData("=XIRR({-10000,2750,4250,3250,2750},{39448,39508,39751,39859,39904})", "0.373362535")]
    [InlineData("=DOLLARDE(1.02,16)", "1.125")]
    [InlineData("=DOLLARFR(1.125,16)", "1.02")]
    [InlineData("=FVSCHEDULE(1,{0.09,0.11,0.1})", "1.33089")]
    public void Finance(string formula, string expected)
    {
        var result = new Calc().Run(formula);
        if (double.TryParse(result, System.Globalization.CultureInfo.InvariantCulture, out var r) && double.TryParse(expected, System.Globalization.CultureInfo.InvariantCulture, out var e))
        {
            Assert.True(Math.Abs(r - e) <= Math.Abs(e) * 2e-9 + 1e-9, $"{result} is not {expected}");
            return;
        }
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("=SZUM(1;2,5)", "3.5")]
    [InlineData("=HA(1>2;\"a\";\"b\")", "b")]
    [InlineData("=ÁTLAG(1;2;3)", "2")]
    [InlineData("=FKERES(2;{1\\\"a\";2\\\"b\"};2;HAMIS)", "b")]
    [InlineData("=DARAB(1;2)", "2")]
    [InlineData("=KEREKÍTÉS(2,345;2)", "2.35")]
    [InlineData("=MA()", "46378")]
    [InlineData("=DÁTUM(2026;12;22)", "46378")]
    [InlineData("=SZÖVEG(1234,5;\"# ##0,00\")", "1 234,50")]
    [InlineData("=SZÖVEG(DÁTUM(2026;12;22);\"éééé.hh.nn\")", "2026.12.22")]
    [InlineData("=HAHIBA(1/0;\"hiba\")", "hiba")]
    [InlineData("=BAL(\"alma\";2)&JOBB(\"alma\";1)", "ala")]
    [InlineData("=ÖSSZEFŰZ(\"a\";1,5)", "a1,5")]
    [InlineData("=IGAZ", "TRUE")]
    [InlineData("=SZUMHA({1\\2\\3};\">1\")", null)]
    [InlineData("=SUM(1;2)", "3")]
    [InlineData("=ÉS(IGAZ;HAMIS)", "FALSE")]
    [InlineData("=ABS(-1,5)", "1.5")]
    public void HungarianNames(string formula, string? expected)
    {
        var calc = new Calc("hu-HU");
        if (expected is null)
        {
            // SUMIF takes only a range.
            Assert.ThrowsAny<Exception>(() => calc.Run(formula) is "#VALUE!" ? throw new InvalidOperationException() : "");
            return;
        }
        Assert.Equal(expected, calc.Run(formula).Replace((char)160, ' '));
    }

    [Theory]
    [InlineData("=SUM(A1:B2)")]
    [InlineData("=SUM($A1:B$2)*-1")]
    [InlineData("=(1+2)*3-4/5^6")]
    [InlineData("=1-(2-3)")]
    [InlineData("=2/(3*4)")]
    [InlineData("=A1&\" \"&B1")]
    [InlineData("=IF(A1>=10,\"yes\",\"no\")")]
    [InlineData("=SUM(A:A,3:4)")]
    [InlineData("=Sheet1!A1+'My sheet'!B2")]
    [InlineData("=SUM(Sheet1:Sheet3!A1)")]
    [InlineData("='O''Brien'!A1")]
    [InlineData("={1,2;\"a\",TRUE}")]
    [InlineData("=-A1^2")]
    [InlineData("=-(A1^2)")]
    [InlineData("=A1%")]
    [InlineData("=#REF!+1")]
    [InlineData("=INDEX(A1:B2,,1)")]
    [InlineData("=SUM((A1,B2))")]
    [InlineData("=SUM(A1:B2 B1:C3)")]
    [InlineData("=[1]Sheet1!A1")]
    [InlineData("=A1#")]
    [InlineData("=@A1:A3")]
    [InlineData("=LET(x,1,x+1)")]
    [InlineData("=LAMBDA(x,x+1)(2)")]
    [InlineData("=SUM(Table1[Price])")]
    [InlineData("=Table1[@Price]*2")]
    [InlineData("=Table1[[#Totals],[Unit price]]")]
    [InlineData("=SUM(Table1[Unit price])")]
    [InlineData("=SUM(Table1[[ Price]])")]
    [InlineData("=SUM(Table1[[Price ]])")]
    [InlineData("=Table1[@[ Price]]")]
    [InlineData("=1.5E+20")]
    [InlineData("=NOT(TRUE)")]
    public void PrintsWhatItReads(string formula)
    {
        var syntax = FormulaSyntax.For("en");
        var tree = Parser.Parse(formula[1..], syntax, 9, 9);
        Assert.Equal(formula, "=" + Printer.Print(tree, syntax, 9, 9));
        // The same through the language of the files and through Hungarian.
        var file = Printer.Print(tree, FormulaSyntax.InFile, 9, 9);
        Assert.Equal(formula, "=" + Printer.Print(Parser.Parse(file, FormulaSyntax.InFile, 9, 9), syntax, 9, 9));
        var hu = FormulaSyntax.For("hu");
        Assert.Equal(formula, "=" + Printer.Print(Parser.Parse(Printer.Print(tree, hu, 9, 9), hu, 9, 9), syntax, 9, 9));
    }

    /// <summary>A name of a column may begin or end with a space; what is written is what Excel writes for it.</summary>
    [Fact]
    public void SpacesAtTheEdgeOfAColumnNameBelongToIt()
    {
        var c = new Calc("en-US") { ["A1"] = " Price", ["B1"] = "Price", ["C1"] = "Price ", ["A2"] = "1", ["B2"] = "20", ["C2"] = "300" };
        c.Ed.RenameTable(c.Ed.MakeTable(c.S, Calc.Range("A1:C2"), true), "T");
        foreach (var (at, formula, file, value) in new[] { ("E1", "=SUM(T[ Price])", "SUM(T[[ Price]])", "1"), ("E2", "=SUM(T[Price])", "SUM(T[Price])", "20"), ("E3", "=SUM(T[Price ])", "SUM(T[[Price ]])", "300") })
        {
            c[at] = formula;
            Assert.Equal((value, file), (c[at], c.S.Cells.Get(Calc.At(at).Row, 4)!.Formula!.FileText(0, 0)));
        }
        var again = Sheets.Files.XlsxReader.Read(Sheets.Files.XlsxWriter.Write(c.Book), System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        again.Calculator.RecalculateAll();
        Assert.Equal(["1", "20", "300"], Enumerable.Range(0, 3).Select(r => Calc.Text(again.Sheets[0].ValueAt(r, 4))));
    }

    [Fact]
    public void FilesHavePrefixesForNewerFunctions()
    {
        string File(string s) => Printer.Print(Parser.Parse(s, FormulaSyntax.For("en"), 0, 0), FormulaSyntax.InFile, 0, 0);
        Assert.Equal("_xlfn.XLOOKUP(1,A2:A3,B2:B3)", File("XLOOKUP(1,A2:A3,B2:B3)"));
        Assert.Equal("_xlfn._xlws.SORT(A2:A3)", File("SORT(A2:A3)"));
        Assert.Equal("_xlfn._xlws.FILTER(A2:A3,B2:B3)", File("FILTER(A2:A3,B2:B3)"));
        Assert.Equal("_xlfn.LET(_xlpm.x,1,_xlpm.x+1)", File("LET(x,1,x+1)"));
        Assert.Equal("_xlfn.STDEV.S(A1:A2)", File("STDEV.S(A1:A2)"));
        Assert.Equal("_xlfn.ANCHORARRAY(B1)", File("B1#"));
        Assert.Equal("NETWORKDAYS.INTL(1,2)", File("NETWORKDAYS.INTL(1,2)"));
        Assert.Equal("SUM(A1)", File("sum(a1)"));
    }

    [Theory]
    [InlineData("=1+")]
    [InlineData("=SUM(1,2")]
    [InlineData("=)")]
    [InlineData("=\"abc")]
    [InlineData("=1 2")]
    [InlineData("=IF()")]
    [InlineData("=SQRT(1,2)")]
    public void WrongFormulasAreRefused(string formula) => Assert.Throws<FormulaException>(() => new Calc().Run(formula));

    [Fact]
    public void ResultsFollowTheirInputs()
    {
        var c = new Calc().Fill("A1", "1/2/3");
        c["B1"] = "=SUM(A1:A3)";
        c["C1"] = "=B1*2";
        c["D1"] = "=SUM(A:A)+C1";
        Assert.Equal("12", c["C1"]);
        c["A2"] = "10";
        Assert.Equal(("14", "28", "42"), (c["B1"], c["C1"], c["D1"]));
        c.Book.History.Undo();
        Assert.Equal(("6", "12", "18"), (c["B1"], c["C1"], c["D1"]));
        c.Book.History.Redo();
        Assert.Equal("42", c["D1"]);
    }

    [Fact]
    public void CirclesAreFoundAndCanBeRepaired()
    {
        var c = new Calc();
        c["A1"] = "=B1+1";
        c["B1"] = "=C1+1";
        Assert.Equal("2", c["A1"]);
        c["C1"] = "=A1";
        Assert.Equal("#CIRCULAR!", c["A1"]);
        c["C1"] = "5";
        Assert.Equal("7", c["A1"]);
        c["D1"] = "=D1";
        Assert.Equal("#CIRCULAR!", c["D1"]);
    }

    /// <summary>Every one of these made Excel take the whole file for damaged, though this program could read it. (Tried with Excel 2024.)</summary>
    [Theory]
    [InlineData("=ROW(1)", "Typing_NeedsCells")]
    [InlineData("=SUMIF(1,A1:A3)", "Typing_NeedsCells")]
    [InlineData("=SUMIF(A1:A3,1,)", "Typing_NeedsCells")]
    [InlineData("=SUMIF(A1:A3,1,B1:B3*1)", "Typing_NeedsCells")]
    [InlineData("=COUNTIF(-A1:A3,1)", "Typing_NeedsCells")]
    [InlineData("=COUNTIF({1},1)", "Typing_NeedsCells")]
    [InlineData("=COUNTIF((1),1)", "Typing_NeedsCells")]
    [InlineData("=COUNTIF(#N/A,1)", "Typing_NeedsCells")]
    [InlineData("=COUNTIF(FILTER(A1:A9,B1:B9),1)", "Typing_NeedsCells")]
    [InlineData("=SUBTOTAL(9,A1:A2,5)", "Typing_NeedsCells")]
    [InlineData("=RANK(1,A1:A3*1)", "Typing_NeedsCells")]
    [InlineData("=OFFSET(,3,1)", "Typing_NeedsCells")]
    [InlineData("=DSUM(1,2,A1:A3)", "Typing_NeedsCells")]
    [InlineData("=1+MAXIFS(D2:D6,6,\"a\")", "Typing_NeedsCells")]
    [InlineData("=SUMIFS(A1:A3,B1:B3,1,C1:C3)", "Typing_Pairs")]
    [InlineData("=IFS(FALSE,1,TRUE)", "Typing_Pairs")]
    [InlineData("=SORTBY(A1:A3,A1:A3,1,A1:A3)", "Typing_Pairs")]
    [InlineData("=1E308", "Typing_TooLarge")]
    [InlineData("=PV(0.1,1E320,500)", "Typing_TooLarge")]
    [InlineData("=C+1", "Typing_NotAName")]
    [InlineData("=C1abc", "Typing_NotAName")]
    [InlineData("=B2:C3x", "Typing_NotAName")]
    [InlineData("=R1C1", "Typing_NotAName")]
    [InlineData("=Sheet1!TRUE", "Typing_NotAName")]
    [InlineData("=R1D(1)", "Typing_NotAName")]
    [InlineData("=C(1)", "Typing_NotAName")]
    [InlineData("=FV?(1)", "Typing_NotAName")]
    [InlineData("=SUM(A1)(3)", "Typing_Wrong")]
    [InlineData("=LET(x,1,x*2,x)", "Typing_LetAsks")]
    [InlineData("=LET(1,1,1)", "Typing_LetAsks")]
    [InlineData("=LET(x,1,x,2,x)", "Typing_LetAsks")]
    [InlineData("=LAMBDA(x,)", "Typing_LetAsks")]
    [InlineData("=LAMBDA(x,x,1)", "Typing_LetAsks")]
    [InlineData("=L$", null)]
    [InlineData("=Sheet1!1A1", null)]
    [InlineData("=#N/A:A1", null)]
    [InlineData("=1:#REF!", null)]
    [InlineData("={2:3}", null)]
    public void WhatExcelCouldNotReadIsNotTaken(string formula, string? reason)
    {
        var c = new Calc();
        var wrong = Assert.Throws<FormulaException>(() => c.Ed.SetInput(c.S, 9, 9, formula));
        Assert.Equal(reason, wrong.Key);
        Assert.Null(wrong.Function);
        Assert.False(c.Book.History.CanUndo);
    }

    /// <summary>And these it reads, so they are taken here, too.</summary>
    [Theory]
    [InlineData("=ROW(#REF!)")]
    [InlineData("=COUNTIF((A1:A2),1)")]
    [InlineData("=COUNTIF(IF(TRUE,A1:A2),1)")]
    [InlineData("=COUNTIF(OFFSET(A1,1,1),1)")]
    [InlineData("=COUNTIF(A1:INDEX(A1:A9,3),1)")]
    [InlineData("=COUNTIF(XLOOKUP(1,A1:A2,B1:B2),1)")]
    [InlineData("=COUNTIF(TAKE(A1:A9,2),1)")]
    [InlineData("=COUNTIF(UNKNOWN(1),1)")]
    [InlineData("=COUNTIF(LET(x,A1:A2,x),1)")]
    [InlineData("=LAMBDA(x,COUNTIF(x,1))(A1:A3)")]
    [InlineData("=LAMBDA(r,c,r*c)(3,4)")]
    [InlineData("=MAKEARRAY(2,2,LAMBDA(r,c,r*c))")]
    [InlineData("=AGGREGATE(14,6,A1:A3*2,1)")]
    [InlineData("=SORTBY(A1:A3,A1:A3,1)")]
    [InlineData("=IFS(TRUE,1)")]
    [InlineData("=SUMM(A1)")]
    [InlineData("=LET(c,LAMBDA(x,x*2),c(4))")]
    [InlineData("=LAMBDA(x,x)(1)(2)")]
    [InlineData("=9.99999999999999E307")]
    [InlineData("=Rate+Col+R_1")]
    [InlineData("=SUBTOTAL(9,A1:A2,B1:B2)")]
    public void WhatExcelReadsIsTaken(string formula)
    {
        var c = new Calc();
        c.Ed.SetInput(c.S, 9, 9, formula);
        Assert.NotNull(c.S.Cells.Get(9, 9)?.Formula);
    }

    /// <summary>Sheets and names that look like references of the other style: without the apostrophes the file is damaged for Excel.</summary>
    [Theory]
    [InlineData("C3PO", "'C3PO'!A1")]
    [InlineData("R2D2", "'R2D2'!A1")]
    [InlineData("c1épület", "'c1épület'!A1")]
    [InlineData("RC2x", "'RC2x'!A1")]
    [InlineData("TRUE", "'TRUE'!A1")]
    [InlineData("Rezsi", "Rezsi!A1")]
    [InlineData("Raktár2", "Raktár2!A1")]
    [InlineData("Címek", "Címek!A1")]
    public void SheetsWithOddNamesStandInApostrophes(string name, string written)
    {
        var c = new Calc();
        c.Ed.AddSheet(1, name);
        c["B2"] = $"='{name}'!A1";
        Assert.Equal(written, c.S.Cells.Get(1, 1)!.Formula!.FileText(1, 1));
        Assert.Equal(name is not ("Rezsi" or "Raktár2" or "Címek"), !Editor.IsValidName(name));
    }

    [Fact]
    public void APlusBeforeRowsIsWrittenSoThatExcelReadsIt()
    {
        var c = new Calc { ["B9"] = "=SUM(+2:3)" };
        Assert.Equal("SUM(+(2:3))", c.S.Cells.Get(8, 1)!.Formula!.FileText(8, 1));
    }

    /// <summary>Tried with Excel.</summary>
    [Theory]
    [InlineData("=SUMIFS(#REF!,#REF!,1)", "#REF!")]
    [InlineData("=SUMIF(#REF!,1)", "#REF!")]
    [InlineData("=COUNTIF(#REF!,1)", "#REF!")]
    [InlineData("=COUNTIFS(A1:A2,1,#REF!,1)", "#REF!")]
    [InlineData("=AVERAGEIFS(A1:A2,#REF!,1)", "#REF!")]
    [InlineData("=XLOOKUP(1,#REF!,#REF!)", "#REF!")]
    [InlineData("=MATCH(1,#REF!,0)", "#REF!")]
    [InlineData("=VLOOKUP(1,#REF!,1,FALSE)", "#REF!")]
    [InlineData("=COUNTIF(A1:A2,#N/A)", "0")]
    public void ARangeThatIsGoneIsToldAsThat(string formula, string expected) => Assert.Equal(expected, new Calc { ["C5"] = formula }["C5"]);

    [Fact]
    public void ArraysSpreadAndAreBlocked()
    {
        var c = new Calc();
        c["A1"] = "=SEQUENCE(3)";
        Assert.Equal("3", c["A3"]);
        c["B1"] = "=SUM(A1#)";
        c["C1"] = "=A2*10";
        Assert.Equal(("6", "20"), (c["B1"], c["C1"]));
        c["A3"] = "x";
        Assert.Equal("#SPILL!", c["A1"]);
        Assert.Equal("", c["A2"]);
        c["A3"] = "";
        Assert.Equal(("1", "3", "6"), (c["A1"], c["A3"], c["B1"]));
        c["A1"] = "=SEQUENCE(5)";
        Assert.Equal("15", c["B1"]);
        c["A1"] = "7";
        Assert.Equal(("", "#REF!"), (c["A2"], c["B1"]));
    }

    [Fact]
    public void LongChainsDoNotOverflow()
    {
        var c = new Calc();
        c["A1"] = "1";
        c["A2"] = "=A1+1";
        c.Ed.Fill(c.S, Calc.Range("A2"), Calc.Range("A2:A20000"));
        Assert.Equal("20000", c["A20000"]);
        c["A1"] = "11";
        Assert.Equal("20010", c["A20000"]);
    }

    [Fact]
    public void NamesWork()
    {
        var c = new Calc().Fill("A1", "10/20");
        c.Ed.DefineName("vat", c.S, Calc.Range("A1"));
        c["B1"] = "=vat*2";
        Assert.Equal("20", c["B1"]);
        c["A1"] = "11";
        Assert.Equal("22", c["B1"]);
        Assert.Throws<EditRefusedException>(() => c.Ed.DefineName("A1", c.S, Calc.Range("A1")));
    }

    /// <summary>A file may hold any text as a formula.</summary>
    [Theory]
    [InlineData("_xlfn.(1)"), InlineData("_xlfn._xlws.()"), InlineData("_xlws.(A1)+1")]
    public void AMarkWithoutANameIsNoFunction(string text)
    {
        if (Parser.TryParse(text, FormulaSyntax.InFile, 0, 0, out var tree))
        {
            Assert.Equal(text, Printer.Print(tree!, FormulaSyntax.InFile, 0, 0));
        }
        Assert.Throws<FormulaException>(() => new Calc().Run("=" + text));
    }

    [Fact]
    public void EveryFunctionHasAName()
    {
        Assert.True(FunctionTable.All.Count() > 400, FunctionTable.All.Count().ToString());
        Assert.Empty(FunctionTable.All.GroupBy(f => f.Name).Where(g => g.Count() > 1).Select(g => g.Key));
        Assert.Empty(FunctionTable.All.GroupBy(f => f.Hungarian).Where(g => g.Count() > 1).Select(g => g.Key));
    }
}
