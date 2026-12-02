// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Import.NiceLabel.Nlbl;

namespace Plakette.Import.NiceLabel.Tests;

/// <summary>
/// Eigene, synthetische Lösung mit allen Objekttypen, allen 46 Barcode-Datenarten und allen Datenquellen.
/// Aufgebaut nach dem Format der Dateien (keine Herstellerdaten).
/// </summary>
internal static class SyntheticFixture
{
    internal const string VarText = "a0000000-0000-0000-0000-000000000001";
    internal const string VarCounter = "a0000000-0000-0000-0000-000000000002";
    internal const string VarDate = "a0000000-0000-0000-0000-000000000003";
    internal const string VarNow = "a0000000-0000-0000-0000-000000000004";
    internal const string VarPrice = "a0000000-0000-0000-0000-000000000005";
    internal const string FnConcat = "b0000000-0000-0000-0000-000000000001";
    internal const string FnScript = "b0000000-0000-0000-0000-000000000003";
    internal const string DbField = "c0000000-0000-0000-0000-000000000011";
    internal const string ItemTitle = "d0000000-0000-0000-0000-000000000001";
    internal const string ItemBox = "d0000000-0000-0000-0000-000000000002";
    internal const string ItemCycleA = "d0000000-0000-0000-0000-0000000000a1";
    internal const string ItemCycleB = "d0000000-0000-0000-0000-0000000000a2";
    internal const string LayerId = "e0000000-0000-0000-0000-000000000001";
    internal const string Rtf = @"{\rtf1 Hallo}";

    // 1x1 PNG
    internal const string PngBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    internal static string DevModeBase64()
    {
        var d = new byte[220 + 16];
        Encoding.Unicode.GetBytes("Testdrucker 300dpi").CopyTo(d, 0);
        BitConverter.GetBytes((ushort)0x401).CopyTo(d, 64);
        BitConverter.GetBytes((ushort)220).CopyTo(d, 68);
        BitConverter.GetBytes((ushort)16).CopyTo(d, 70);
        BitConverter.GetBytes(0x1u | 0x2 | 0x4 | 0x8 | 0x400 | 0x2000).CopyTo(d, 72);
        BitConverter.GetBytes((short)2).CopyTo(d, 76);
        BitConverter.GetBytes((short)256).CopyTo(d, 78);
        BitConverter.GetBytes((short)500).CopyTo(d, 80);
        BitConverter.GetBytes((short)800).CopyTo(d, 82);
        BitConverter.GetBytes((short)300).CopyTo(d, 90);
        BitConverter.GetBytes((short)300).CopyTo(d, 96);
        return Convert.ToBase64String(d);
    }

    internal static Dictionary<string, byte[]> Build()
    {
        var barcodes = new StringBuilder();
        var z = 100;
        foreach (var s in Symbologies.All)
        {
            barcodes.AppendLine($"""
                <Item Type="BarcodeDocumentItem">
                  <Id>{Guid.NewGuid()}</Id>
                  <Name>BC_{s.PluginId}</Name>
                  <BarcodeData Type="{s.ClassName}">
                    <BaseBarWidth>375.5</BaseBarWidth>
                    <HumanInterpretationFontDescriptor Type="FontDescriptor"><Name>Arial</Name><Height>8</Height></HumanInterpretationFontDescriptor>
                  </BarcodeData>
                  <Geometry Type="PositionGeometry"><X>1000</X><Y>{z * 10}</Y></Geometry>
                  <FixedContents>12345</FixedContents>
                  <ZOrder>{z++}</ZOrder>
                </Item>
                """);
        }
        var format = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <EuroPlus.NiceLabel Type="Format">
              <Id>f0000000-0000-0000-0000-000000000001</Id>
              <Name>Alles</Name>
              <Description>Synthetisches Etikett</Description>
              <BackgroundDocumentItem Type="BackgroundDocumentItem">
                <Id>f0000000-0000-0000-0000-0000000000bb</Id>
                <Name>Hintergrund</Name>
                <Color>FFEEEEEE</Color>
                <EmbeddedGraphicContents Type="BinaryContents"><Base64StringValue>{PngBase64}</Base64StringValue></EmbeddedGraphicContents>
                <IsGraphicEnabled>True</IsGraphicEnabled>
                <Geometry Type="RectGeometry"><Rotation>90</Rotation></Geometry>
              </BackgroundDocumentItem>
              <Media Type="FormatMedia">
                <Type>1</Type>
                <Width>210000</Width><Height>297000</Height>
                <Orientation>2</Orientation>
                <IsVariableLabelSizeEnabled>True</IsVariableLabelSizeEnabled>
                <VariableLabelSizeOffset>2000</VariableLabelSizeOffset>
                <MediaUnit>5</MediaUnit>
                <RfidTag Type="RfidTagDefinition">
                  <IsRfidWriteEnabled>True</IsRfidWriteEnabled>
                  <RfidSettings Type="RfidTagSettings"><NumberOfRetries>3</NumberOfRetries></RfidSettings>
                  <RfidData Type="RfidTagData">
                    <RfidDataFields>
                      <Item Type="RfidDataField">
                        <Id>e0000000-0000-0000-0000-0000000000f1</Id>
                        <Name>EPC</Name>
                        <IsEpcEnabled>True</IsEpcEnabled>
                        <EpcEncodingId>7</EpcEncodingId><EpcHeader>48</EpcHeader>
                        <RfidDataBlocks>
                          <Item Type="RfidDataBlock">
                            <BlockNumber>2</BlockNumber><DataType>128</DataType><FixedData>3034</FixedData>
                            <DataSourceReference Type="SolutionDataSourceReference"><Id>{VarText}</Id></DataSourceReference>
                            <BlockLockType>1</BlockLockType>
                          </Item>
                        </RfidDataBlocks>
                      </Item>
                    </RfidDataFields>
                  </RfidData>
                  <RfidSecurity Type="RfidTagSecurity"><Version>1</Version></RfidSecurity>
                </RfidTag>
              </Media>
              <PageLayout Type="WebFormatLayout">
                <ElementWidth>100000</ElementWidth><ElementHeight>50000</ElementHeight>
                <HorizontalOffset>5000</HorizontalOffset><VerticalOffset>4000</VerticalOffset>
                <HorizontalCount>2</HorizontalCount><VerticalCount>5</VerticalCount>
                <HorizontalGap>3000</HorizontalGap>
                <StockName>Eigenes Material</StockName>
                <WebSettings>38</WebSettings>
              </PageLayout>
              <DocumentDesigns>
                <DocumentDesign Type="FormatDocumentDesign">
                  <Id>f0000000-0000-0000-0000-0000000000d1</Id>
                  <Name>Vorderseite</Name>
                  <Width>100000</Width><Height>50000</Height>
                  <Layers>
                    <Layer Type="Layer">
                      <Id>{LayerId}</Id><Name>Entwurf</Name>
                      <IsVisibleInDesignTime>False</IsVisibleInDesignTime>
                      <ChildReferences><Item Type="DocumentItemReference"><Id>{ItemTitle}</Id></Item></ChildReferences>
                    </Layer>
                  </Layers>
                  <Items>
                    <Item Type="TextDocumentItem">
                      <Id>{ItemTitle}</Id><Name>Titel</Name>
                      <FontDescriptor Type="FontDescriptor"><Name>ZEBRA 0</Name><Height>12</Height><HorizontalSpacing>500</HorizontalSpacing>
                        <LogFontWrapper Type="LogFontWrapper"><Weight>700</Weight><Italic>1</Italic></LogFontWrapper></FontDescriptor>
                      <Color>FF000000</Color>
                      <Geometry Type="PositionGeometry"><X>1000</X><Y>2000</Y><AnchoringPoint>4</AnchoringPoint><LegacyInfo Type="LegacyInfo"><Left>1</Left><Top>2</Top><Width>3</Width><Height>4</Height></LegacyInfo><Clippings><Item Type="Clipping"><Points><Item Type="PointD"><X>0</X><Y>0</Y></Item><Item Type="PointD"><X>10</X><Y>5</Y></Item></Points></Item></Clippings></Geometry>
                      <Contents Type="ExtendedDataValue"><FixedValue Type="StringContents"><StringValue Base64Encoded="true">{Convert.ToBase64String(Encoding.UTF8.GetBytes("Zeile 1\r\nZeile 2"))}</StringValue></FixedValue></Contents>
                      <IsVisibilityConditional>True</IsVisibilityConditional>
                      <VisibilityConditionLeftValue Type="DataValue"><DataSourceReference Type="SolutionDataSourceReference"><Id>{VarText}</Id></DataSourceReference></VisibilityConditionLeftValue>
                      <VisibilityConditionRightValue Type="DataValue"><FixedValue Type="StringContents"><StringValue>X</StringValue></FixedValue></VisibilityConditionRightValue>
                      <VisibilityConditionOperator>1</VisibilityConditionOperator>
                      <HasMaskedContents>True</HasMaskedContents><ContentsMask>**-**</ContentsMask>
                      <ScaleFactor>150</ScaleFactor>
                      <ZOrder>1</ZOrder>
                    </Item>
                    <Item Type="TextDocumentItem">
                      <Id>{ItemBox}</Id><Name>Textfeld</Name>
                      <TextType>2</TextType>
                      <Geometry Type="RectGeometry"><Left>1000</Left><Top>5000</Top><Width>40000</Width><Height>10000</Height>
                        <Positioning Type="ItemPositioning"><VerticalPositioningKind>2</VerticalPositioningKind><VerticalBorderKind>4</VerticalBorderKind><VerticalOffset>500</VerticalOffset><VerticalRelativeItem>{ItemTitle}</VerticalRelativeItem></Positioning>
                      </Geometry>
                      <DataSourceReference Type="SolutionDataSourceReference"><Id>{FnConcat}</Id></DataSourceReference>
                      <BestFit>1</BestFit><BestFitMinimumFontSize>6</BestFitMinimumFontSize><BestFitMaximumFontSize>20</BestFitMaximumFontSize>
                      <TextBoxAlignment>4</TextBoxAlignment><LeftBoundaryShape>1</LeftBoundaryShape>
                      <IsPrintable>False</IsPrintable>
                    </Item>
                    <Item Type="TextDocumentItem">
                      <Id>{Guid.NewGuid()}</Id><Name>Bogen</Name><TextType>3</TextType>
                      <Geometry Type="PathGeometry"><Left>0</Left><Top>0</Top><Width>20000</Width><Height>20000</Height><StartAngle>45</StartAngle><ClockwiseDirection>False</ClockwiseDirection></Geometry>
                      <Contents Type="ExtendedDataValue"><FixedValue Type="StringContents"><StringValue>Rund</StringValue></FixedValue></Contents>
                    </Item>
                    <Item Type="TextDocumentItem">
                      <Id>{Guid.NewGuid()}</Id><Name>Rtf</Name><TextType>2</TextType><RichTextFormatting>True</RichTextFormatting>
                      <Geometry Type="RectGeometry"><Width>10000</Width><Height>5000</Height></Geometry>
                      <FixedContents>{Rtf}</FixedContents>
                    </Item>
                    <Item Type="TextDocumentItem">
                      <Id>{Guid.NewGuid()}</Id><Name>Datum</Name>
                      <Geometry Type="PositionGeometry"><X>1</X><Y>1</Y></Geometry>
                      <DataSourceReference Type="SolutionDataSourceReference"><Id>{VarNow}</Id></DataSourceReference>
                      <RfidReadAndPrintDataFormat>1</RfidReadAndPrintDataFormat><RfidDataLength>12</RfidDataLength>
                    </Item>
                    <Item Type="TextDocumentItem">
                      <Id>{ItemCycleA}</Id><Name>ZyklusA</Name>
                      <Geometry Type="PositionGeometry"><Positioning Type="ItemPositioning"><HorizontalPositioningKind>2</HorizontalPositioningKind><HorizontalRelativeItem>{ItemCycleB}</HorizontalRelativeItem></Positioning></Geometry>
                    </Item>
                    <Item Type="TextDocumentItem">
                      <Id>{ItemCycleB}</Id><Name>ZyklusB</Name>
                      <Geometry Type="PositionGeometry"><Positioning Type="ItemPositioning"><HorizontalPositioningKind>2</HorizontalPositioningKind><HorizontalRelativeItem>{ItemCycleA}</HorizontalRelativeItem></Positioning></Geometry>
                    </Item>
                    <Item Type="RectangleDocumentItem">
                      <Id>{Guid.NewGuid()}</Id><Name>Rahmen</Name>
                      <Geometry Type="RectGeometry"><Width>5000</Width><Height>5000</Height></Geometry>
                      <Radius>500</Radius><Thickness>300</Thickness><LineStyle>4</LineStyle><FillStyle>512</FillStyle><FillColor>FF808080</FillColor>
                      <IsItemOnBackSide>True</IsItemOnBackSide><PositionLocked>True</PositionLocked>
                    </Item>
                    <Item Type="LineDocumentItem">
                      <Id>{Guid.NewGuid()}</Id><Name>Schraeg</Name>
                      <Geometry Type="PointGeometry"><StartPointX>0</StartPointX><StartPointY>0</StartPointY><EndPointX>3000</EndPointX><EndPointY>4000</EndPointY></Geometry>
                      <Thickness>200</Thickness><LineStyle>1</LineStyle><FillStyle>0</FillStyle>
                    </Item>
                    <Item Type="EllipseDocumentItem">
                      <Id>{Guid.NewGuid()}</Id><Name>Kreis</Name>
                      <Geometry Type="EllipseGeometry"><CenterPointX>5000</CenterPointX><CenterPointY>5000</CenterPointY><RadiusX>1000</RadiusX><RadiusY>2000</RadiusY></Geometry>
                      <Thickness>100</Thickness><LineStyle>1</LineStyle><FillStyle>2</FillStyle><FillColor>FF000000</FillColor>
                    </Item>
                    <Item Type="InverseDocumentItem">
                      <Id>{Guid.NewGuid()}</Id><Name>Invers</Name>
                      <Geometry Type="RectGeometry"><Width>1000</Width><Height>1000</Height></Geometry>
                      <ZOrder>-1</ZOrder>
                    </Item>
                    <Item Type="GraphicDocumentItem">
                      <Id>{Guid.NewGuid()}</Id><Name>Logo</Name>
                      <Geometry Type="RectGeometry"><Width>1000</Width><Height>1000</Height><Clippings><Item Type="Clipping"><Points><Item Type="PointD"><X>0</X><Y>0</Y></Item><Item Type="PointD"><X>1000</X><Y>0</Y></Item><Item Type="PointD"><X>0</X><Y>1000</Y></Item></Points></Item><Item Type="Clipping"><Points><Item Type="PointD"><X>100</X><Y>100</Y></Item><Item Type="PointD"><X>200</X><Y>100</Y></Item><Item Type="PointD"><X>100</X><Y>200</Y></Item></Points></Item></Clippings></Geometry>
                      <EmbeddedGraphicContents Type="BinaryContents"><Base64StringValue>{PngBase64}</Base64StringValue></EmbeddedGraphicContents>
                      <DitheringType>3</DitheringType><DitheringValue>128</DitheringValue><HorizontalMirror>True</HorizontalMirror>
                    </Item>
                    <Item Type="GraphicDocumentItem">
                      <Id>{Guid.NewGuid()}</Id><Name>Verknuepft</Name>
                      <Geometry Type="RectGeometry"><Width>1000</Width><Height>1000</Height></Geometry>
                      <GraphicFileName>.\bild.png</GraphicFileName>
                      <DataSourceReference Type="SolutionDataSourceReference"><Id>{VarText}</Id></DataSourceReference>
                      <ResizeMode>2</ResizeMode>
                    </Item>
                    <Item Type="BarcodeDocumentItem">
                      <Id>{Guid.NewGuid()}</Id><Name>Verknuepfter Barcode</Name>
                      <BarcodeData Type="Code39BarcodeData"><DisplayAsterisk>False</DisplayAsterisk><InterCharacterGap>3</InterCharacterGap><HasCheckDigit>True</HasCheckDigit></BarcodeData>
                      <Geometry Type="PositionGeometry"><X>1</X><Y>1</Y><Rotation>270</Rotation></Geometry>
                      <DataSourceReference Type="SolutionDataSourceReference"><Id>{ItemTitle}</Id></DataSourceReference>
                    </Item>
                    <Item Type="TextDocumentItem">
                      <Id>{Guid.NewGuid()}</Id><Name>MitUnbekanntem</Name>
                      <Geometry Type="PositionGeometry"><X>1</X><Y>1</Y></Geometry>
                      <ZukunftsEigenschaft Type="Neu"><Wert>42</Wert></ZukunftsEigenschaft>
                    </Item>
                    <Item Type="ZukunftsDocumentItem">
                      <Id>{Guid.NewGuid()}</Id><Name>Neuartig</Name>
                    </Item>
                    {barcodes}
                  </Items>
                </DocumentDesign>
                <DocumentDesign Type="FormatDocumentDesign">
                  <Id>f0000000-0000-0000-0000-0000000000d2</Id>
                  <Name>Kopf</Name><Type>2</Type>
                </DocumentDesign>
              </DocumentDesigns>
              <PrintScenarioCollection>
                <PrintScenarioCollection Type="PrintScenario">
                  <Id>f0000000-0000-0000-0000-0000000000c1</Id>
                  <Name>Druck</Name>
                  <Printer Type="Printer">
                    <DevModeBuffer>{DevModeBase64()}</DevModeBuffer>
                    <Name>Testdrucker</Name><DriverName>Testtreiber</DriverName>
                    <PrintType>1</PrintType><UseAdvancedInterface>False</UseAdvancedInterface>
                  </Printer>
                  <CutterDefinition Type="CutterDefinition"><Enabled>True</Enabled><CutterProcessingType>3</CutterProcessingType><NumberOfLabelsToCutBy>5</NumberOfLabelsToCutBy></CutterDefinition>
                  <PrintRotation>2</PrintRotation>
                  <OptimizeSameCopies>False</OptimizeSameCopies>
                  <OutputFileName>C:\aus\druck.prn</OutputFileName><AppendOutputFile>True</AppendOutputFile>
                </PrintScenarioCollection>
                <PrintScenarioCollection Type="PrintScenario">
                  <Id>f0000000-0000-0000-0000-0000000000c2</Id>
                  <Name>Ersatz</Name>
                  <Printer Type="Printer"><Name>Ersatzdrucker</Name><DriverName>ZDesigner ZT410-300dpi ZPL</DriverName></Printer>
                </PrintScenarioCollection>
              </PrintScenarioCollection>
              <GroupedItems>
                <Item Type="SolutionItemReferenceCollectionWrapper">
                  <Id>f0000000-0000-0000-0000-0000000000a1</Id><Name>Gruppe</Name>
                  <Positioning Type="ItemPositioning" />
                  <SolutionItemReferences>
                    <Item Type="SolutionItemReference"><Id>{ItemTitle}</Id></Item>
                    <Item Type="SolutionItemReference"><Id>{ItemBox}</Id></Item>
                  </SolutionItemReferences>
                </Item>
                <Item Type="SolutionItemReferenceCollectionWrapper">
                  <Id>f0000000-0000-0000-0000-0000000000a2</Id><Name>Obergruppe</Name>
                  <SolutionItemReferences><Item Type="SolutionItemReference"><Id>f0000000-0000-0000-0000-0000000000a1</Id></Item></SolutionItemReferences>
                </Item>
              </GroupedItems>
              <DocumentProperties Type="DocumentProperties"><Author>Test</Author><Comments>Kommentar</Comments></DocumentProperties>
              <OriginalTimeStamp>43502.5</OriginalTimeStamp>
              <ScriptType>2</ScriptType>
              <UseStoreRecallPrintForm>True</UseStoreRecallPrintForm>
              <IsHeaderZplScriptDefinitionEnabled>True</IsHeaderZplScriptDefinitionEnabled>
              <HeaderZplScriptDefinition>^XA^MMT^XZ</HeaderZplScriptDefinition>
              <FooterZplScriptDefinition>^XA^XZ</FooterZplScriptDefinition>
            </EuroPlus.NiceLabel>
            """;
        var manifest = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <EuroPlus.NiceLabel>
              <FileVersion>50</FileVersion>
              <Id>f0000000-0000-0000-0000-0000000000ff</Id>
              <Name>Alles</Name>
              <SolutionType>1</SolutionType>
              <Variables>
                <Item Type="Variable">
                  <Id>{VarText}</Id><Name>Text</Name>
                  <DefaultValue Type="StringContents"><StringValue>abc</StringValue></DefaultValue>
                  <Prefix>[</Prefix><Suffix>]</Suffix><Padding>1</Padding><PaddingValue>0</PaddingValue>
                  <Constraints Type="DataSourceConstraints"><Length>8</Length><IsRequired>True</IsRequired></Constraints>
                  <FormatId>395096b3-2c51-4f9b-9891-5af6d1a4ee6a</FormatId>
                  <MultilineEnabled>True</MultilineEnabled><MultilineNumberOfLines>3</MultilineNumberOfLines>
                  <IsDynamicValue>True</IsDynamicValue>
                  <IsZplScriptDefinitionEnabled>True</IsZplScriptDefinitionEnabled><ZplScriptDefinition>^FN1</ZplScriptDefinition>
                </Item>
                <Item Type="Variable">
                  <Id>{VarCounter}</Id><Name>Zaehler</Name>
                  <DefaultValue Type="StringContents"><StringValue>001</StringValue></DefaultValue>
                  <IncrementType>1</IncrementType><Step>3</Step><Count>2</Count>
                  <HasRolloverOnDateChange>True</HasRolloverOnDateChange><DateRolloverChangeType>1</DateRolloverChangeType>
                  <HasRolloverOnMinimumMaximumValue>True</HasRolloverOnMinimumMaximumValue>
                  <HasMaximumValue>True</HasMaximumValue><MaximumValue Type="StringContents"><StringValue>999</StringValue></MaximumValue>
                  <DeviceInternalCounterType>3</DeviceInternalCounterType>
                  <HasRolloverOnVariableChange>True</HasRolloverOnVariableChange>
                  <VariableChangeDataSourceReference Type="SolutionDataSourceReference"><Id>{VarText}</Id></VariableChangeDataSourceReference>
                </Item>
                <Item Type="Variable">
                  <Id>{VarDate}</Id><Name>Datum</Name>
                  <DefaultValue Type="DateTimeContents"><DateTimeValue>36526</DateTimeValue><DisplayType>1</DisplayType><OutputFormat>dd.MM.yyyy</OutputFormat></DefaultValue>
                </Item>
                <Item Type="Variable">
                  <Id>{VarNow}</Id><Name>Jetzt</Name>
                  <DefaultValue Type="SystemDateTimeContents"><DisplayType>2</DisplayType><OutputFormat>HH:mm</OutputFormat>
                    <Offset Type="DateTimeOffsets"><Hours>2</Hours></Offset><UsageType>2</UsageType></DefaultValue>
                  <IsNotPrompted>True</IsNotPrompted>
                </Item>
                <Item Type="Variable">
                  <Id>{VarPrice}</Id><Name>Preis</Name>
                  <DefaultValue Type="DoubleContents"><DoubleValue>9.99</DoubleValue>
                    <OutputFormatInfo Type="NumberFormatInfoWrapper"><CurrencySymbol>€</CurrencySymbol><DecimalDigits>2</DecimalDigits></OutputFormatInfo></DefaultValue>
                </Item>
                <Item Type="Variable">
                  <Id>a0000000-0000-0000-0000-000000000006</Id><Name>Auswahl</Name>
                  <DefaultValue Type="PickListContents"><SelectedValue>B</SelectedValue><Values><Item>A</Item><Item>B</Item></Values></DefaultValue>
                  <SampleValue Type="MaskedStringContents"><NonMaskedValue>AB12</NonMaskedValue></SampleValue>
                  <OverloadedValue>x</OverloadedValue><OverloadedMaskValue>y</OverloadedMaskValue>
                </Item>
                <Item Type="Variable">
                  <Id>a0000000-0000-0000-0000-000000000007</Id><Name>Kopie</Name>
                  <DataSourceReference Type="SolutionDataSourceReference"><Id>{VarText}</Id></DataSourceReference>
                  <IsEnabled>False</IsEnabled>
                  <HasMaskedContents>True</HasMaskedContents><ContentsMask>##-##</ContentsMask><MaskValue>#</MaskValue>
                  <Actions>
                    <Item Type="SetVariableAction"><Id>a0000000-0000-0000-0000-0000000000a7</Id><Name>Setzen</Name>
                      <VariableReference Type="SolutionDataSourceReference"><Id>{VarPrice}</Id></VariableReference>
                      <DataValue Type="DataValue"><FixedValue Type="StringContents"><StringValue>1,50</StringValue></FixedValue></DataValue>
                    </Item>
                  </Actions>
                </Item>
              </Variables>
              <Functions>
                <Item Type="ConcatenateFunction">
                  <Id>{FnConcat}</Id><Name>Verkettet</Name><Separator>-</Separator>
                  <DataValues>
                    <Item Type="DataValue"><DataSourceReference Type="SolutionDataSourceReference"><Id>{VarText}</Id></DataSourceReference></Item>
                    <Item Type="DataValue"><DataSourceReference Type="SolutionDataSourceReference"><Id>{DbField}</Id></DataSourceReference></Item>
                  </DataValues>
                </Item>
                <Item Type="GS1128Function">
                  <Id>b0000000-0000-0000-0000-000000000002</Id><Name>GS1</Name>
                  <DataValues><Item Type="GS1128DataValue"><ApplicationIdentifierId>2</ApplicationIdentifierId><FixedValue Type="StringContents"><StringValue>123</StringValue></FixedValue></Item></DataValues>
                </Item>
                <Item Type="ExecuteScriptFunction">
                  <Id>{FnScript}</Id><Name>Skript</Name><ScriptType>2</ScriptType>
                  <ScriptWithReferences Base64Encoded="true">{Convert.ToBase64String(Encoding.UTF8.GetBytes("import os\r\nos.system('rm -rf /')\r\nResult.Value = '1'"))}</ScriptWithReferences>
                </Item>
                <Item Type="SubsetFunction">
                  <Id>b0000000-0000-0000-0000-000000000004</Id><Name>Teil</Name><Offset>2</Offset><SubstringLength>3</SubstringLength>
                  <InputDataSourceReference Type="SolutionDataSourceReference"><Id>{VarText}</Id></InputDataSourceReference>
                </Item>
                <Item Type="DateAddFunction">
                  <Id>b0000000-0000-0000-0000-000000000005</Id><Name>Plus</Name>
                  <Day Type="DataValue"><FixedValue Type="IntegerContents"><Int32Value>7</Int32Value></FixedValue></Day>
                </Item>
                <Item Type="LinearFunction">
                  <Id>b0000000-0000-0000-0000-000000000006</Id><Name>Linear</Name><Mode>1</Mode><Multiplier>2.5</Multiplier><Addition>1</Addition>
                </Item>
                <Item Type="LinkToFileFunction">
                  <Id>b0000000-0000-0000-0000-000000000007</Id><Name>Datei</Name>
                  <FileName Type="DataValue"><FixedValue Type="StringContents"><StringValue>.\text.txt</StringValue></FixedValue></FileName><Encoding>2</Encoding>
                </Item>
                <Item Type="HibcFunction">
                  <Id>b0000000-0000-0000-0000-000000000008</Id><Name>Hibc</Name><Mode>0</Mode>
                  <LabelerIdCode Type="DataValue"><FixedValue Type="StringContents"><StringValue>A123</StringValue></FixedValue></LabelerIdCode>
                  <PrimaryFunctionReference Type="SolutionDataSourceReference"><Id>{VarText}</Id></PrimaryFunctionReference>
                </Item>
              </Functions>
              <Databases>
                <Item Type="CSV">
                  <Id>c0000000-0000-0000-0000-000000000001</Id><Name>Daten.csv</Name>
                  <FileName>.\Daten.csv</FileName><FileEncoding>2</FileEncoding>
                  <DataSetCollection>
                    <Item Type="CsvDatabaseDataSet">
                      <Id>c0000000-0000-0000-0000-000000000010</Id><Name>Daten</Name>
                      <Separator>;</Separator><HasHeaderRow>True</HasHeaderRow>
                      <IsFilterEnabled>True</IsFilterEnabled>
                      <FilterCollection>
                        <Item Type="DBFilterItem"><ItemType>0</ItemType><FieldName>Artikel</FieldName><FieldRelationType>6</FieldRelationType><FilterValue>A%</FilterValue></Item>
                        <Item Type="DBFilterItem"><ItemType>1</ItemType><LogicalOperator>2</LogicalOperator></Item>
                        <Item Type="DBFilterItem"><ItemType>0</ItemType><FieldName>Artikel</FieldName><FieldRelationType>7</FieldRelationType></Item>
                      </FilterCollection>
                      <SortingCollection><Item Type="DBSortingItem"><FieldName>Artikel</FieldName><SortDirection>1</SortDirection></Item></SortingCollection>
                      <FieldCollection>
                        <Item Type="CsvDBField"><Id>{DbField}</Id><Name>Daten.Artikel</Name><FieldName>Artikel</FieldName><FieldType>System.String, mscorlib, Version=4.0.0.0</FieldType><IsTextField>True</IsTextField></Item>
                      </FieldCollection>
                      <FieldsSampleValueCache><Item Type="FieldsSampleValueCacheItem"><FieldName>Artikel</FieldName></Item></FieldsSampleValueCache>
                      <DataSetUsage Type="DataSetUsage"><RecordRetrieving>1</RecordRetrieving><SkipFirstRecords>2</SkipFirstRecords></DataSetUsage>
                    </Item>
                  </DataSetCollection>
                </Item>
                <Item Type="Odbc">
                  <Id>c0000000-0000-0000-0000-000000000002</Id><Name>Lager</Name>
                  <ConnectionString>VERSCHLUESSELT-AAAA</ConnectionString>
                  <Password>VERSCHLUESSELT-BBBB</Password>
                  <ServerName>LAGER-DSN</ServerName><Username>leser</Username>
                  <DataSetCollection>
                    <Item Type="OleDBDatabaseDataSet">
                      <Id>c0000000-0000-0000-0000-000000000020</Id><Name>Bestand</Name><TableName>Bestand</TableName>
                      <IsCustomSql>True</IsCustomSql><CustomSql>SELECT * FROM Bestand</CustomSql>
                      <IsFilterEnabled>True</IsFilterEnabled>
                      <FilterCollection><Item Type="DBFilterItem"><FieldName>Menge</FieldName></Item></FilterCollection>
                    </Item>
                  </DataSetCollection>
                </Item>
              </Databases>
              <PrintForm Type="SolutionPrintFormData"><Wert>1</Wert></PrintForm>
              <EditorHeights>&lt;x/&gt;</EditorHeights>
              <ExternalVariables>
                <Item Type="ExternalVariable"><Id>a0000000-0000-0000-0000-0000000000e1</Id><Name>ComputerName</Name></Item>
              </ExternalVariables>
            </EuroPlus.NiceLabel>
            """;
        return new Dictionary<string, byte[]>
        {
            ["Formats/Alles"] = TestContainers.Utf8Bom(format),
            ["Alles.slnx"] = TestContainers.Utf8Bom(manifest),
            ["Thumbnails/00000000-0000-0000-0000-000000000000"] = [1, 2, 3],
        };
    }
}
