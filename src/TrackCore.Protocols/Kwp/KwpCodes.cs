namespace TrackCore.Protocols.Kwp;

/// <summary>KWP2000-Dienste und negative Antwortcodes (ISO 14230-3).</summary>
public static class KwpCodes
{
    // Gesetzlich genormte OBD-Dienste (SAE J1979), nur lesend
    public const byte ObdCurrentData = 0x01;
    public const byte ObdStoredCodes = 0x03;
    public const byte ObdVehicleInformation = 0x09;

    // Dienste (Service Identifier)
    public const byte StartDiagnosticSession = 0x10;
    public const byte EcuReset = 0x11;
    public const byte ClearDiagnosticInformation = 0x14;
    public const byte ReadStatusOfDtc = 0x17;
    public const byte ReadDtcByStatus = 0x18;
    public const byte ReadDtcInformation = 0x19;
    public const byte ReadEcuIdentification = 0x1A;
    public const byte ReadDataByLocalIdentifier = 0x21;
    public const byte ReadDataByCommonIdentifier = 0x22;
    public const byte ReadMemoryByAddress = 0x23;
    public const byte SecurityAccess = 0x27;
    public const byte DynamicallyDefineLocalIdentifier = 0x2C;

    /// <summary>BMW: Unterfunktion von 0x2C, die Messwerte zu einer Liste von Kennungen sofort zurückgibt (reines Lesen).</summary>
    public const byte ReadByIdentifierList = 0x10;

    /// <summary>So viele Kennungen nimmt eine Anfrage „2C 10“ auf.</summary>
    public const int MaxIdentifiersPerRead = 10;
    public const byte WriteDataByCommonIdentifier = 0x2E;
    public const byte InputOutputControlByIdentifier = 0x2F;
    public const byte InputOutputControlByLocalIdentifier = 0x30;
    public const byte StartRoutineByLocalIdentifier = 0x31;
    public const byte RequestDownload = 0x34;
    public const byte RequestUpload = 0x35;
    public const byte TransferData = 0x36;
    public const byte RequestTransferExit = 0x37;
    public const byte WriteDataByLocalIdentifier = 0x3B;
    public const byte WriteMemoryByAddress = 0x3D;
    public const byte TesterPresent = 0x3E;
    public const byte StartCommunication = 0x81;
    public const byte StopCommunication = 0x82;

    public const byte NegativeResponse = 0x7F;
    public const byte PositiveResponseOffset = 0x40;

    // Diagnosesitzungen
    public const byte DefaultSession = 0x81;
    public const byte ProgrammingSession = 0x85;
    public const byte UdsDefaultSession = 0x01;
    public const byte UdsExtendedSession = 0x03;
    public const byte VagStandardSession = 0x89;

    // Negative Response Codes
    public const byte NrcGeneralReject = 0x10;
    public const byte NrcServiceNotSupported = 0x11;
    public const byte NrcSubFunctionNotSupported = 0x12;
    public const byte NrcBusyRepeatRequest = 0x21;
    public const byte NrcConditionsNotCorrect = 0x22;
    public const byte NrcRequestOutOfRange = 0x31;
    public const byte NrcSecurityAccessDenied = 0x33;
    public const byte NrcResponsePending = 0x78;
    public const byte NrcServiceNotSupportedInActiveSession = 0x80;

    public static string DescribeNrc(byte code) => code switch
    {
        0x10 => "allgemeine Ablehnung",
        0x11 => "Dienst nicht unterstützt",
        0x12 => "Unterfunktion nicht unterstützt / ungültiges Format",
        0x21 => "beschäftigt – bitte wiederholen",
        0x22 => "Bedingungen nicht erfüllt",
        0x23 => "Routine nicht abgeschlossen",
        0x31 => "Anfrage außerhalb des zulässigen Bereichs",
        0x33 => "Sicherheitszugriff verweigert",
        0x35 => "ungültiger Schlüssel",
        0x36 => "zu viele Versuche",
        0x37 => "Wartezeit noch nicht abgelaufen",
        0x40 => "Download nicht akzeptiert",
        0x50 => "Upload nicht akzeptiert",
        0x71 => "Übertragung unterbrochen",
        0x78 => "Anfrage erhalten – Antwort folgt",
        0x80 => "Dienst in aktueller Sitzung nicht unterstützt",
        _ => "unbekannter Code",
    };

    public static string DescribeService(byte sid) => sid switch
    {
        0x01 => "OBD-Messwerte",
        0x03 => "OBD-Fehlercodes",
        0x09 => "OBD-Fahrzeugdaten",
        0x10 => "StartDiagnosticSession",
        0x11 => "ECUReset",
        0x14 => "ClearDiagnosticInformation",
        0x17 => "ReadStatusOfDTC",
        0x18 => "ReadDTCByStatus",
        0x19 => "ReadDTCInformation",
        0x1A => "ReadECUIdentification",
        0x21 => "ReadDataByLocalIdentifier",
        0x22 => "ReadDataByCommonIdentifier",
        0x23 => "ReadMemoryByAddress",
        0x27 => "SecurityAccess",
        0x2C => "DynamicallyDefineLocalIdentifier",
        0x2E => "WriteDataByCommonIdentifier",
        0x30 => "InputOutputControl",
        0x31 => "StartRoutine",
        0x34 => "RequestDownload",
        0x35 => "RequestUpload",
        0x36 => "TransferData",
        0x37 => "RequestTransferExit",
        0x3B => "WriteDataByLocalIdentifier",
        0x3D => "WriteMemoryByAddress",
        0x3E => "TesterPresent",
        0x81 => "StartCommunication",
        0x82 => "StopCommunication",
        _ => "unbekannter Dienst",
    };
}
