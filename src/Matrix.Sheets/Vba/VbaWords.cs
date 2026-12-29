// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Vba;

/// <summary>What a macro has to do with.</summary>
public enum VbaAct
{
    // In the workbook, or on the screen only.
    Cells, Looks, Sheets, Lists, Talks, Settings,

    // Outside.
    Prints, Books, Files, Data, Mail, Web, Programs, Windows, Timer, Macros,

    /// <summary>It hides what it does.</summary>
    Hidden,
}

/// <summary>How much there is to think about.</summary>
public enum VbaWeight
{
    /// <summary>It stays in the workbook.</summary>
    Inside,

    /// <summary>It leaves the workbook in a way that is usual and does little harm: printing, opening a workbook.</summary>
    Mild,

    /// <summary>It reaches files, the network, other programs. Suspicious when it starts by itself.</summary>
    Outside,

    /// <summary>What harmful macros do and others hardly ever need.</summary>
    Suspicious,
}

/// <summary>Why something is suspicious.</summary>
public enum VbaReason
{
    None, RunsProgram, UnseenProgram, Downloads, Deletes, Memory, Keys, Registry, Management, WritesMacros, InPieces, Packed, OutOfSight, Compiled, OldSheets, OutsideTemplate, StartsItself,
}

/// <summary>What is known of the words of VBA and Excel. Capital and small letters are the same there.</summary>
public static class VbaWords
{
    internal readonly record struct Meaning(VbaAct Act, VbaWeight Weight, VbaReason Reason = VbaReason.None);

    private static HashSet<string> Set(string words) => new(words.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> Keywords = Set(
        "addressof alias and any as attribute boolean byref byte byval call case cdecl const currency date debug decimal declare defbool defbyte defcur defdate defdbl defint deflng defobj defsng defstr defvar "
        + "dim do double each else elseif empty end endif enum eqv erase error event exit explicit false for friend function get global gosub goto if imp implements in input integer is let lib like line lock long longlong longptr loop lset "
        + "me mod module name new next not nothing null object on open option optional or output paramarray preserve print private property ptrsafe public put raiseevent random read redim rem reset resume return rset seek select set shared single "
        + "static step stop string sub text then to true type typeof unlock until variant wend while with withevents write xor base compare binary append access");

    // Of the words above those that are mostly ordinary names.
    private static readonly HashSet<string> Seldom = Set("text base module explicit compare binary append access random output read");

    /// <summary>The words the language is made of, for showing them.</summary>
    public static bool IsKeyword(string word) => Keywords.Contains(word) && !Seldom.Contains(word);

    // ---- What can stand by itself ----

    private static readonly HashSet<string> Functions = Set(
        "abs array asc ascb ascw atn cbool cbyte ccur cdate cdbl cdec choose chr chrb chrw cint clng clnglng clngptr close command cos csng cstr curdir cvar cvdate cverr dateadd datediff datepart dateserial datevalue day ddb "
        + "dir doevents environ eof err exp fileattr filedatetime filelen filter fix format formatcurrency formatdatetime formatnumber formatpercent freefile fv getallsettings getattr getobject getsetting hex hour iif imestatus inputb "
        + "inputbox instr instrb instrrev int ipmt irr isarray isdate isempty iserror ismissing isnull isnumeric isobject join lbound lcase left leftb len lenb loadpicture loc lof log ltrim mid midb minute mirr month monthname msgbox now nper npv "
        + "oct partition pmt ppmt pv qbcolor rate replace rgb right rightb rnd round rtrim second seek sgn shell sin sln space spc split sqr str strcomp strconv strreverse switch syd tab tan time timer timeserial timevalue trim typename ubound ucase "
        + "userforms val varptr strptr objptr vartype weekday weekdayname year createobject callbyname randomize load unload beep appactivate chdir chdrive filecopy kill mkdir rmdir setattr sendkeys savesetting deletesetting width vba interaction filesystem "
        + "strings conversion information datetime collection dictionary regexp stdole msforms office excel "
        // Of the application, without its name before them.
        + "application activecell activechart activesheet activewindow activeworkbook addins calculate cells charts columns commandbars creator evaluate excel4macrosheets executeexcel4macro intersect names range rows run selection sheets thisworkbook "
        + "union windows workbooks worksheetfunction worksheets parent hyperlinks usedrange activeprinter dialogs shapes listobjects pivottables chartobjects chartobject autofilter protect unprotect activate printout pagesetup userform controls repaint hide show "
        + "unloadme caption visible enabled target win16 win32 win64 mac vba6 vba7");

    // Type names, and what is before the dot in them.
    private static readonly HashSet<string> Types = Set(
        "workbook worksheet chart window shape shaperange hyperlink name comment style listobject listcolumn listrow pivottable pivotcache pivotfield pivotitem querytable autofilter font interior border borders characters validation formatcondition "
        + "databar colorscale iconset oleobject commandbar commandbarbutton commandbarcontrol commandbarpopup filedialog filesystemobject textstream file folder drive adodb connection recordset stream field fields parameter msxml2 dao database recordsets "
        + "control textbox combobox listbox checkbox optionbutton togglebutton frame commandbutton label image multipage spinbutton scrollbar returninteger returnboolean dataobject scripting vbscript_regexp_55 match matches submatches iribbonui iribboncontrol "
        + "outlook word powerpoint access shell32 mshtml shdocvw winhttp point points series axis axes sparkline sparklinegroup slicer slicercache listrows listcolumns errobject iunknown idispatch olevariant hresult longptr");

    // ---- What comes after a dot ----

    private static readonly HashSet<string> Members = Set(
        // Application and workbook
        "activecell activechart activesheet activewindow activeworkbook activeprinter activate add addcomment addfields adddatafield address addresslocal advancedfilter application areas arrange asktoupdatelinks author autofill autofilter autofiltermode autofit "
        + "automaticstyles axes axisgroup background bold border borderaround borders bottom build builtindocumentproperties calculate calculatefull calculation calculationstate caller cancel caption categories cells centerfooter centerheader centerhorizontally "
        + "centervertically change changefileaccess characters chart chartarea charts chartobjects charttitle charttype checkspelling clear clearcomments clearcontents clearformats clearhyperlinks clearnotes clearoutline clearallfilters close codename color colorindex "
        + "column columndifferences columnfields columngrand columns columnwidth columnwidths commandbars comment comments connections consolidate convertformula copy copyfromrecordset copypicture count countlarge counta create creator currentpage currentregion "
        + "customdocumentproperties cut cutcopymode databodyrange datalabels datafields datarange datatable date1904 delete dependents description directdependents directprecedents dirty displayalerts displayformat displayformulabar displayfullscreen displaygridlines "
        + "displayheadings displaypagebreaks displaystatusbar displayworkbooktabs displayzeros draft enabled enablecalculation enablecancelkey enableevents enableautofilter enableoutlining end entirecolumn entirerow err errors evaluate exclusiveaccess export "
        + "exportasfixedformat field filterMode filters find findnext findprevious firstpagenumber fittopagestall fittopageswide followhyperlink font fontstyle footermargin formatconditions formula formula2 formula2r1c1 formulaarray formulahidden formulalocal formular1c1 "
        + "formular1c1local freezepanes fullname functionwizard getopenfilename getsaveasfilename getpivotdata goalseek goto gridlines group hasarray hasautoformat hasdatalabels hasformula haslegend hastitle hasvbproject headerfooter headermargin height hidden hide "
        + "horizontalalignment hyperlinks hwnd id increasedecimal indentlevel index inputbox insert insertindent interactive interior intersect italic item items join justify key keys left leftfooter leftheader leftmargin legend linestyle listcolumns listheadertextrange "
        + "listnames listobjects listrows locked macrooptions markerstyle maxchange maximumscale maxiterations merge mergearea mergecells minimumscale minorunit majorunit move movenext msgbox name names newwindow next notetext numberformat numberformatlocal offset "
        + "onaction onkey ontime openText opentext open operatingsystem order orientation outline outlinelevel pagebreak pagebreaks pagesetup paperorientation papersize parent parse password paste pastespecial path pathseparator pattern patterncolor patterncolorindex pictures "
        + "pivotcache pivotcaches pivotfields pivotitems pivotselect pivottables plotarea points precedents prefixcharacter previous printarea printcommunication printgridlines printheadings printoptions printout printpreview printquality printtitlecolumns "
        + "printtitlerows protect protectcontents protectstructure protectsharing querytable querytables quit range rangeselection readonly recalculate refresh refreshall refreshtable removeduplicates replace reset resize restore rightfooter rightheader rightmargin row "
        + "rowdifferences rowfields rowgrand rowheight rows run save saveas saveascopy savecopyas saved screenupdating scroll scrollarea scrollcolumn scrollrow select selection selecteditems series seriescollection newseries setsourcedata setrange apply header matchcase "
        + "sortmethod shadow shapes sheets sheetsinnewworkbook show showalldata showdetail showlevels showtotals size sort sortfields sortfields2 specialcells split splitcolumn splitrow standardheight standardwidth statusbar stockhistory strikethrough style styles "
        + "subscript subtotal superscript tab tabcolor tables tablerange1 tablerange2 tablestyle text texttocolumns themecolor themefont thisworkbook throwupdate tickLabels tintandshade title top topleftcell topmargin totalsrowrange transpose type underline undo ungroup "
        + "union unlist unmerge unprotect updatelinks usedrange username usestandardheight usestandardwidth validation value value2 values verticalalignment view visible visiblerange volatile wait weight width windows windowstate workbooks worksheetfunction worksheets "
        + "wraptext xvalues zoom addchart addchart2 addpicture addshape addtextbox addline addconnector addformcontrol addoleobject addsmartart allnodes nodes addnode smartart smartartlayouts hassmartart regroup groupitems parentgroup connector connectorformat connectionsitecount rerouteconnections "
        + "beginconnect endconnect begindisconnect enddisconnect beginconnected endconnected beginconnectedshape endconnectedshape beginconnectionsite endconnectionsite textframe textframe2 textrange fill forecolor backcolor schemecolor rgb objectthemecolor solid transparency line lockaspectratio placement scaleheight scalewidth "
        + "altertext alternativetext displayunit version cdate onentry operator formula1 formula2 errortitle errormessage inputtitle inputmessage showerror showinput ignoreblank incelldropdown setfirstpriority stopiftrue priority modify "
        // Functions of the sheet
        + "sum sumif sumifs countif countifs countblank average averageif averageifs max min large small median mode vlookup hlookup lookup xlookup match index round rounddown roundup ceiling floor trim proper text textjoin substitute search iferror isnumber istext iserror isna "
        + "rank stdev var product sumproduct eomonth edate networkdays workday weeknum rept rand randbetween sequence unique filter pi power "
        // Forms
        + "listindex list listcount additem removeitem setfocus controls controltiptext tabindex tabstop backstyle borderstyle bordercolor multiselect selected column columncount boundcolumn rowsource controlsource maxlength passwordchar multiline startupposition repaint "
        + "tag groupname triplestate alignment autosize picture ondblclick layout initialize terminate queryclose click dblclick "
        // Things from other libraries
        + "exists compareMode comparemode removeall remove count test execute global ignorecase multiline submatches firstindex length raise number source clear lastdllerror helpfile helpcontext print assert "
        + "writeline readline readall read write skipline atendofstream closefile fso getfilename getbasename getextensionname getparentfoldername getabsolutepathname buildpath getfile files subfolders folders drives drive freespace datecreated datelastmodified shortpath "
        + "eof bof fields movefirst movelast moveprevious recordcount requery activeconnection connectionstring commandtext commandtype cursorlocation cursortype locktype timeout parameters createparameter append mode position charset state status statustext to cc bcc subject body "
        + "htmlbody attachments display send from recipients vba interaction strings filesystem");

    // ---- What it means ----

    /// <summary>Standing by itself, or after "VBA.".</summary>
    internal static readonly Dictionary<string, Meaning> Free = Make(
        (VbaAct.Cells, VbaWeight.Inside, VbaReason.None, "range cells activecell selection rows columns union intersect usedrange evaluate names"),
        (VbaAct.Sheets, VbaWeight.Inside, VbaReason.None, "sheets worksheets"),
        (VbaAct.Lists, VbaWeight.Inside, VbaReason.None, "charts activechart shapes listobjects pivottables chartobjects"),
        (VbaAct.Talks, VbaWeight.Inside, VbaReason.None, "msgbox inputbox beep"),
        (VbaAct.Files, VbaWeight.Mild, VbaReason.None, "dir curdir chdir chdrive filelen filedatetime getattr freefile"),
        (VbaAct.Files, VbaWeight.Outside, VbaReason.None, "filecopy mkdir setattr"),
        (VbaAct.Files, VbaWeight.Suspicious, VbaReason.Deletes, "kill rmdir"),
        (VbaAct.Windows, VbaWeight.Mild, VbaReason.None, "environ getsetting getallsettings savesetting deletesetting"),
        (VbaAct.Programs, VbaWeight.Suspicious, VbaReason.RunsProgram, "shell ddeinitiate ddeexecute ddepoke dderequest"),
        (VbaAct.Programs, VbaWeight.Outside, VbaReason.None, "appactivate sendkeys"),
        (VbaAct.Macros, VbaWeight.Mild, VbaReason.None, "callbyname"),
        (VbaAct.Macros, VbaWeight.Outside, VbaReason.None, "executeexcel4macro"));

    private static readonly HashSet<string> Asking = Set("createobject getobject");

    /// <summary>Such a call stays one, even where something is given to its name as if it were a variable.</summary>
    internal static bool IsCall(string name) => Asking.Contains(name) || Free.TryGetValue(name, out var m) && m.Weight >= VbaWeight.Outside;

    /// <summary>What a list, a type or an event is called says nothing about a procedure of that name: the call is still there.</summary>
    internal static bool IsHidden(string name) => !IsCall(name) && !(Member.TryGetValue(name, out var m) && m.Weight == VbaWeight.Suspicious);

    private static readonly HashSet<string> Declaring = Set("public private global friend dim const declare enum type event option implements attribute");

    /// <summary>Outside of the procedures a line begins with one of these.</summary>
    internal static bool BeginsDeclaration(VbaToken token) => token.Kind == VbaTokenKind.Word && Declaring.Contains(token.Text);

    /// <summary>After a dot, whatever stands before it.</summary>
    internal static readonly Dictionary<string, Meaning> Member = Make(
        (VbaAct.Cells, VbaWeight.Inside, VbaReason.None, "range cells offset resize value value2 formula formular1c1 formulalocal formulaarray formula2 clearcontents clear pastespecial paste autofill find replace currentregion usedrange specialcells activecell selection copyfromrecordset"),
        (VbaAct.Looks, VbaWeight.Inside, VbaReason.None, "interior font borders numberformat numberformatlocal columnwidth rowheight autofit horizontalalignment verticalalignment wraptext merge unmerge mergecells clearformats borderaround"),
        (VbaAct.Sheets, VbaWeight.Inside, VbaReason.None, "sheets worksheets insert entirerow entirecolumn tabcolor protect unprotect"),
        (VbaAct.Lists, VbaWeight.Inside, VbaReason.None, "sort autofilter advancedfilter removeduplicates showalldata pivottables pivotcaches listobjects chartobjects charts addchart addchart2 seriescollection subtotal texttocolumns formatconditions validation shapes pictures"),
        (VbaAct.Talks, VbaWeight.Inside, VbaReason.None, "msgbox inputbox statusbar"),
        (VbaAct.Settings, VbaWeight.Inside, VbaReason.None, "screenupdating displayalerts enableevents calculation cutcopymode"),
        (VbaAct.Prints, VbaWeight.Mild, VbaReason.None, "printout printpreview activeprinter"),
        (VbaAct.Books, VbaWeight.Mild, VbaReason.None, "saveas savecopyas opentext openxml getopenfilename getsaveasfilename filedialog updatelinks"),
        (VbaAct.Files, VbaWeight.Mild, VbaReason.None, "fileexists folderexists getfile getfolder getspecialfolder gettempname opentextfile exportasfixedformat export"),
        (VbaAct.Files, VbaWeight.Outside, VbaReason.None, "copyfile movefile copyfolder movefolder createtextfile createfolder loadfromfile"),
        (VbaAct.Files, VbaWeight.Suspicious, VbaReason.Deletes, "deletefile deletefolder"),
        (VbaAct.Data, VbaWeight.Mild, VbaReason.None, "querytables refreshall connections openrecordset opendatabase importxml xmlimport"),
        (VbaAct.Mail, VbaWeight.Outside, VbaReason.None, "sendmail sendforreview mailenvelope createitem routingslip"),
        (VbaAct.Web, VbaWeight.Outside, VbaReason.None, "followhyperlink navigate navigate2 responsetext setrequestheader"),
        (VbaAct.Web, VbaWeight.Suspicious, VbaReason.Downloads, "responsebody downloadfile savetofile"),
        (VbaAct.Programs, VbaWeight.Suspicious, VbaReason.RunsProgram, "shellexecute exec createshortcut ddeinitiate ddeexecute ddepoke dderequest"),
        (VbaAct.Programs, VbaWeight.Outside, VbaReason.None, "sendkeys"),
        (VbaAct.Windows, VbaWeight.Mild, VbaReason.None, "expandenvironmentstrings specialfolders regread"),
        (VbaAct.Windows, VbaWeight.Suspicious, VbaReason.Registry, "regwrite regdelete"),
        (VbaAct.Windows, VbaWeight.Suspicious, VbaReason.Management, "execquery execmethod"),
        (VbaAct.Timer, VbaWeight.Mild, VbaReason.None, "ontime onkey"),
        (VbaAct.Macros, VbaWeight.Outside, VbaReason.None, "executeexcel4macro addins addins2 comaddins"),
        (VbaAct.Macros, VbaWeight.Suspicious, VbaReason.WritesMacros, "vbproject vbcomponents codemodule addfromstring addfromfile insertlines createeventproc automationsecurity registerxll addfromguid"));

    /// <summary>What programs and parts of Windows are called when they are asked for by name; the longest beginning counts. An empty meaning is harmless.</summary>
    private static readonly (string Name, Meaning? What)[] Objects =
    [
        ("scripting.dictionary", null), ("vbscript.regexp", null), ("system.collections.", null), ("system.text.", null), ("msxml2.domdocument", null), ("microsoft.xmldom", null), ("forms.", null), ("htmlfile", null), ("new:{1c3b4210-f441-11ce-b9ea-00aa006b1a69}", null),
        ("scripting.filesystemobject", new(VbaAct.Files, VbaWeight.Mild)), ("adodb.stream", new(VbaAct.Files, VbaWeight.Outside)),
        ("msxml2.xmlhttp", new(VbaAct.Web, VbaWeight.Outside)), ("msxml2.serverxmlhttp", new(VbaAct.Web, VbaWeight.Outside)), ("microsoft.xmlhttp", new(VbaAct.Web, VbaWeight.Outside)), ("winhttp.", new(VbaAct.Web, VbaWeight.Outside)), ("internetexplorer.", new(VbaAct.Web, VbaWeight.Outside)),
        ("adodb.", new(VbaAct.Data, VbaWeight.Mild)), ("dao.", new(VbaAct.Data, VbaWeight.Mild)), ("adox.", new(VbaAct.Data, VbaWeight.Mild)),
        ("outlook.", new(VbaAct.Mail, VbaWeight.Outside)), ("cdo.", new(VbaAct.Mail, VbaWeight.Outside)), ("cdonts.", new(VbaAct.Mail, VbaWeight.Outside)),
        ("word.", new(VbaAct.Programs, VbaWeight.Mild)), ("excel.", new(VbaAct.Programs, VbaWeight.Mild)), ("powerpoint.", new(VbaAct.Programs, VbaWeight.Mild)), ("access.", new(VbaAct.Programs, VbaWeight.Mild)),
        ("wscript.shell", new(VbaAct.Programs, VbaWeight.Suspicious, VbaReason.RunsProgram)), ("shell.application", new(VbaAct.Programs, VbaWeight.Suspicious, VbaReason.RunsProgram)), ("shell.explorer", new(VbaAct.Web, VbaWeight.Outside)),
        ("new:", new(VbaAct.Programs, VbaWeight.Suspicious, VbaReason.UnseenProgram)), ("script:", new(VbaAct.Programs, VbaWeight.Suspicious, VbaReason.Downloads)), ("wscript.network", new(VbaAct.Windows, VbaWeight.Mild)),
        ("schedule.service", new(VbaAct.Programs, VbaWeight.Suspicious, VbaReason.RunsProgram)), ("winmgmts:", new(VbaAct.Windows, VbaWeight.Suspicious, VbaReason.Management)), ("wbemscripting.", new(VbaAct.Windows, VbaWeight.Suspicious, VbaReason.Management)),
        ("msscriptcontrol.", new(VbaAct.Hidden, VbaWeight.Suspicious, VbaReason.WritesMacros)), ("scriptcontrol", new(VbaAct.Hidden, VbaWeight.Suspicious, VbaReason.WritesMacros)),
    ];

    /// <summary>What it means to ask for this program. Null: nothing to speak of. One that is not known is another program.</summary>
    internal static Meaning? ObjectOf(string name)
    {
        name = name.Trim().ToLowerInvariant();
        foreach (var o in Objects.OrderByDescending(o => o.Name.Length))
        {
            if (name.StartsWith(o.Name, StringComparison.Ordinal))
            {
                return o.What;
            }
        }
        return new Meaning(VbaAct.Programs, VbaWeight.Outside);
    }

    /// <summary>Kinds of things that are made with "New", or that a variable is made for, when the project knows their library.</summary>
    internal static readonly Dictionary<string, string> Classes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["wshshell"] = "wscript.shell", ["iwshshell"] = "wscript.shell", ["iwshshell3"] = "wscript.shell", ["wshnetwork"] = "wscript.network", ["filesystemobject"] = "scripting.filesystemobject",
        ["xmlhttp"] = "msxml2.xmlhttp", ["xmlhttp30"] = "msxml2.xmlhttp", ["xmlhttp40"] = "msxml2.xmlhttp", ["xmlhttp60"] = "msxml2.xmlhttp", ["serverxmlhttp"] = "msxml2.serverxmlhttp", ["serverxmlhttp30"] = "msxml2.serverxmlhttp", ["serverxmlhttp60"] = "msxml2.serverxmlhttp",
        ["winhttprequest"] = "winhttp.", ["internetexplorer"] = "internetexplorer.", ["internetexplorermedium"] = "internetexplorer.", ["swbemlocator"] = "wbemscripting.", ["swbemservices"] = "wbemscripting.", ["mailitem"] = "outlook.",
    };

    /// <summary>Functions of Windows, without the A or W at their end. What is not here is only named.</summary>
    internal static readonly Dictionary<string, Meaning> Windows = Make(
        (VbaAct.Web, VbaWeight.Suspicious, VbaReason.Downloads, "urldownloadtofile urldownloadtocachefile urlopenblockingstream"),
        (VbaAct.Web, VbaWeight.Outside, VbaReason.None, "internetopen internetopenurl internetconnect internetreadfile httpopenrequest httpsendrequest ftpgetfile ftpputfile winhttpopen winhttpconnect socket connect wsastartup"),
        (VbaAct.Programs, VbaWeight.Suspicious, VbaReason.RunsProgram, "shellexecute shellexecuteex winexec createprocess createprocessasuser createprocesswithlogon"),
        (VbaAct.Windows, VbaWeight.Suspicious, VbaReason.Memory, "virtualalloc virtualallocex virtualprotect virtualprotectex writeprocessmemory readprocessmemory createthread createremotethread openprocess openthread queueuserapc resumethread setthreadcontext heapcreate loadlibrary loadlibraryex getprocaddress ntallocatevirtualmemory "
            + "rtlcreateuserthread ntcreatethreadex callwindowproc enumsystemlocales enumsystemlanguagegroups enumtimeformats enumdateformats enumchildwindows createtimerqueuetimer certenumsystemstore mapviewoffile createfilemapping"),
        (VbaAct.Windows, VbaWeight.Suspicious, VbaReason.Keys, "setwindowshookex getasynckeystate getkeyboardstate"),
        (VbaAct.Windows, VbaWeight.Suspicious, VbaReason.Registry, "regsetvalue regsetvalueex regcreatekey regcreatekeyex regdeletekey regdeletevalue"),
        (VbaAct.Files, VbaWeight.Suspicious, VbaReason.Deletes, "deletefile removedirectory shfileoperation"),
        (VbaAct.Windows, VbaWeight.Mild, VbaReason.None, "sleep gettickcount gettickcount64 timegettime queryperformancecounter queryperformancefrequency findwindow findwindowex getforegroundwindow setforegroundwindow getactivewindow showwindow getwindowtext getwindowlong setwindowlong getwindowlongptr setwindowlongptr "
            + "drawmenubar getcursorpos setcursorpos getsystemmetrics getdc releasedc getdevicecaps messagebeep beep playsound sndplaysound mcisendstring getusername getcomputername openclipboard closeclipboard emptyclipboard setclipboarddata getclipboarddata globalalloc globallock globalunlock globalsize globalfree lstrcpy getlocaltime getsystemtime"));

    /// <summary>Programs that are often used by harmful macros, as they are written in a command.</summary>
    internal static readonly string[] Commands = ["powershell", "pwsh", "cmd.exe", "cmd /", "cmd.exe /", "mshta", "wscript.exe", "cscript", "regsvr32", "rundll32", "certutil", "bitsadmin", "schtasks", "wmic ", "msiexec", "installutil", "msbuild"];

    /// <summary>What Excel calls by itself; the rest of the name of a macro that begins with "workbook_".</summary>
    internal static readonly HashSet<string> OnOpening = Set("auto_open autoopen autoexec workbook_open workbook_activate workbook_windowactivate document_open");

    internal static readonly HashSet<string> OnClosing = Set("auto_close autoclose workbook_beforeclose workbook_deactivate workbook_windowdeactivate document_close");

    /// <summary>What a control in a sheet tells of without anybody pressing it.</summary>
    internal static readonly HashSet<string> ControlByItself = Set("layout painted painting resize gotfocus lostfocus mousemove mousehover mouseenter mouseleave addcontrol beforenavigate2 navigatecomplete2 documentcomplete downloadcomplete downloadbegin progresschange titlechange statuschange "
        + "onconnecting ondisconnected onauthenticationwarningdisplayed change scroll activate zoom");

    private static Dictionary<string, Meaning> Make(params (VbaAct Act, VbaWeight Weight, VbaReason Reason, string Names)[] all)
    {
        var made = new Dictionary<string, Meaning>(StringComparer.OrdinalIgnoreCase);
        foreach (var (act, weight, reason, names) in all)
        {
            foreach (var name in names.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                made.Add(name, new Meaning(act, weight, reason));
            }
        }
        return made;
    }

    // ---- What is known at all ----

    private static readonly string[] ConstantsOf = ["vb", "xl", "mso", "ad", "db", "ol", "wd", "pp", "fm", "rgb"];

    /// <summary>A word of the language, of its functions, or of Excel.</summary>
    internal static bool Knows(string name) => Keywords.Contains(name) || Functions.Contains(name) || Types.Contains(name) || Free.ContainsKey(name) || Classes.ContainsKey(name) || IsConstant(name);

    internal static bool KnowsMember(string name) => Members.Contains(name) || Member.ContainsKey(name) || Functions.Contains(name) || Types.Contains(name) || Classes.ContainsKey(name) || IsConstant(name);

    private static bool IsConstant(string name) => ConstantsOf.Any(p => name.Length > p.Length + 2 && name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
}
