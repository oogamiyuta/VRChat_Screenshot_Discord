Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Drawing.Imaging
Imports System.IO

''' <summary>
''' Discord の添付上限に合わせた自動リサイズ・JPEG 変換 (decision26)。
'''
''' 従来は JPEG 品質の二分探索だけだったため、品質を最低まで落としても
''' 上限を超える大きなスクリーンショット (高解像度・ノイズ多め) では
''' 送信が失敗し、また JPEG 化してもファイル名が .png のままだった。
''' ここでは「品質二分探索 → 駄目なら解像度を段階的に縮小して再探索」し、
''' 変換時は拡張子を .jpg に変える。上限以下・圧縮OFFのときは原画のまま送る。
''' 原画ファイル自体は読み取るだけで、決して書き換えない (送信専用コピーの変換)。
'''
''' hub291: 変換した場合は変換前後のサイズ・使ったJPEG品質・倍率・寸法を
''' PreparedImage に残し、送信側がログへ記録できるようにした。また最初の
''' 縮小段階として長辺上限 (MaxLongEdgePixels) を加えた: 8K級のスクリーン
''' ショットを原寸のまま品質探索すると時間がかかるため、先に長辺を抑える。
''' 無効化は従来どおり Compression 設定 (compressionEnabled=False) で行う。
''' </summary>
Public Class PreparedImage
    Public Property Bytes As Byte()
    Public Property FileName As String = String.Empty
    Public Property ContentType As String = "image/png"
    Public Property WasConverted As Boolean = False
    Public Property Width As Integer = 0
    Public Property Height As Integer = 0
    ''' <summary>変換前の元画像サイズ (bytes)。未変換時も入る。</summary>
    Public Property OriginalSizeBytes As Long = 0
    ''' <summary>変換に使ったJPEG品質 (1-100)。未変換時は 0。</summary>
    Public Property Quality As Long = 0
    ''' <summary>変換時の縮小倍率 (原寸=1.0)。未変換時は 1.0。</summary>
    Public Property Scale As Double = 1.0
    ''' <summary>変換後サイズ (bytes)。</summary>
    Public ReadOnly Property FinalSizeBytes As Long
        Get
            Return If(Bytes Is Nothing, 0, Bytes.LongLength)
        End Get
    End Property
    ''' <summary>
    ''' hub452: 変換が「送信時だけの一時変換」であり、元ファイルが
    ''' Prepare の前後で不変だった (ハッシュ・サイズ・更新時刻で照合) か。
    ''' Prepare が全経路で設定する。送信側は False のとき送信を中止する。
    ''' </summary>
    Public Property OriginalUnchangedVerified As Boolean = False
End Class

Public Module DiscordImagePreparer

    ''' <summary>Discord の1ファイルあたり添付上限 (既存UIの「10MB圧縮」と同じ)。</summary>
    Public Const DiscordFileSizeLimitBytes As Long = 10L * 1024L * 1024L

    Private Const MinQuality As Long = 10
    Private Const MaxQuality As Long = 100

    ''' <summary>縮小の最初の段階で適用する長辺の上限 (px、4K相当)。</summary>
    Public Const MaxLongEdgePixels As Integer = 3840

    ''' <summary>長辺を MaxLongEdgePixels 以下にするための倍率 (不要なら 1.0)。</summary>
    Public Function LongEdgeScale(width As Integer, height As Integer) As Double
        Dim longEdge As Integer = Math.Max(width, height)
        If longEdge <= MaxLongEdgePixels Then Return 1.0
        Return MaxLongEdgePixels / CDbl(longEdge)
    End Function

    ''' <summary>
    ''' ログ用の変換サマリ (変換前bytes -> 変換後bytes、品質、倍率、寸法)。
    ''' 言語に依存しない数値だけの形式にし、送信側はそのまま記録できる。
    ''' </summary>
    Public Function DescribeConversion(prepared As PreparedImage) As String
        If prepared Is Nothing Then Return String.Empty
        If Not prepared.WasConverted Then
            Return String.Format("{0} bytes (not converted)", prepared.OriginalSizeBytes)
        End If
        Return String.Format("{0} bytes -> {1} bytes (quality={2}, scale={3:0.00}, {4}x{5})",
                             prepared.OriginalSizeBytes, prepared.FinalSizeBytes,
                             prepared.Quality, prepared.Scale, prepared.Width, prepared.Height)
    End Function

    ''' <summary>
    ''' 縮小段階 (原寸に対する倍率)。品質だけでは収まらない場合に順に試す。
    ''' </summary>
    Public Function ScaleSteps() As Double()
        Return New Double() {1.0, 0.85, 0.7, 0.55, 0.4, 0.3, 0.2, 0.12}
    End Function

    ''' <summary>倍率を適用した寸法 (最小16px、縦横比維持)。</summary>
    Public Function ScaledSize(width As Integer, height As Integer, scale As Double) As Size
        Return New Size(Math.Max(16, CInt(Math.Round(width * scale))),
                        Math.Max(16, CInt(Math.Round(height * scale))))
    End Function

    ''' <summary>
    ''' 送信に使う画像バイト列を用意する。
    ''' 上限以下、または圧縮OFFなら原画をそのまま返す。
    ''' 上限超過かつ圧縮ONなら JPEG 化 (必要ならリサイズ) して上限以下にする。
    ''' どうしても収まらない場合は、試した中で最も小さい結果を返す
    ''' (送信側で失敗として表面化し、リトライキューへ入る)。
    ''' </summary>
    Public Function Prepare(imagePath As String,
                            Optional limitBytes As Long = DiscordFileSizeLimitBytes,
                            Optional compressionEnabled As Boolean = True) As PreparedImage
        Dim originalBytes As Byte() = File.ReadAllBytes(imagePath)
        Dim originalName As String = Path.GetFileName(imagePath)
        ' hub452: 元ファイル不変の検証用指紋 (送信時だけ変換し、元は書き換えない保証)
        Dim originalHash As String = ComputeContentHash(originalBytes)
        Dim originalWriteUtc As DateTime = File.GetLastWriteTimeUtc(imagePath)

        If Not compressionEnabled OrElse originalBytes.LongLength <= limitBytes Then
            Return New PreparedImage With {
                .Bytes = originalBytes,
                .FileName = originalName,
                .ContentType = ContentTypeForExtension(Path.GetExtension(originalName)),
                .WasConverted = False,
                .OriginalSizeBytes = originalBytes.LongLength,
                .OriginalUnchangedVerified = VerifyOriginalUnchanged(
                    imagePath, originalHash, originalBytes.LongLength, originalWriteUtc)}
        End If

        Using source As Image = Image.FromFile(imagePath)
            Dim best As Byte() = Nothing
            Dim bestSize As New Size(source.Width, source.Height)
            Dim bestQuality As Long = 0
            Dim bestScale As Double = 1.0
            ' 長辺上限を全段階へ先行適用する (原寸が上限以下なら倍率は 1.0 のまま)
            Dim edgeScale As Double = LongEdgeScale(source.Width, source.Height)

            For Each stepScale In ScaleSteps()
                Dim scale As Double = stepScale * edgeScale
                Dim targetSize As Size = ScaledSize(source.Width, source.Height, scale)
                Using bitmap As Bitmap = RenderBitmap(source, targetSize)
                    Dim encoded = EncodeJpegBestQuality(bitmap, limitBytes)
                    Dim candidate As Byte() = encoded.Bytes
                    If candidate IsNot Nothing AndAlso
                       (best Is Nothing OrElse candidate.LongLength < best.LongLength) Then
                        best = candidate
                        bestSize = targetSize
                        bestQuality = encoded.Quality
                        bestScale = scale
                    End If
                    If best IsNot Nothing AndAlso best.LongLength <= limitBytes Then
                        Exit For
                    End If
                End Using
            Next

            If best Is Nothing Then
                ' エンコード自体に失敗した場合は原画を返す (送信側で表面化)
                Return New PreparedImage With {
                    .Bytes = originalBytes, .FileName = originalName,
                    .ContentType = ContentTypeForExtension(Path.GetExtension(originalName)),
                    .WasConverted = False,
                    .OriginalSizeBytes = originalBytes.LongLength,
                    .OriginalUnchangedVerified = VerifyOriginalUnchanged(
                        imagePath, originalHash, originalBytes.LongLength, originalWriteUtc)}
            End If

            Return New PreparedImage With {
                .Bytes = best,
                .FileName = Path.ChangeExtension(originalName, ".jpg"),
                .ContentType = "image/jpeg",
                .WasConverted = True,
                .Width = bestSize.Width,
                .Height = bestSize.Height,
                .OriginalSizeBytes = originalBytes.LongLength,
                .Quality = bestQuality,
                .Scale = bestScale,
                .OriginalUnchangedVerified = VerifyOriginalUnchanged(
                    imagePath, originalHash, originalBytes.LongLength, originalWriteUtc)}
        End Using
    End Function

    ''' <summary>
    ''' 上限以下に収まる最高品質の JPEG を二分探索で探す。
    ''' 最低品質でも収まらない場合は、その最低品質の結果を返す
    ''' (呼び出し側が縮小して再試行する)。
    ''' </summary>
    Private Function EncodeJpegBestQuality(bitmap As Bitmap, limitBytes As Long) As (Bytes As Byte(), Quality As Long)
        Dim encoder As ImageCodecInfo = ImageCodecInfo.GetImageEncoders().
            FirstOrDefault(Function(c) c.FormatID = ImageFormat.Jpeg.Guid)
        If encoder Is Nothing Then Return (Nothing, 0)

        Dim low As Long = MinQuality
        Dim high As Long = MaxQuality
        Dim bestFit As Byte() = Nothing
        Dim bestFitQuality As Long = 0
        Dim smallest As Byte() = Nothing
        Dim smallestQuality As Long = 0

        While low <= high
            Dim mid As Long = (low + high) \ 2
            Dim encoded As Byte() = EncodeJpeg(bitmap, encoder, mid)
            If smallest Is Nothing OrElse encoded.LongLength < smallest.LongLength Then
                smallest = encoded
                smallestQuality = mid
            End If
            If encoded.LongLength <= limitBytes Then
                bestFit = encoded
                bestFitQuality = mid
                low = mid + 1
            Else
                high = mid - 1
            End If
        End While

        If bestFit IsNot Nothing Then Return (bestFit, bestFitQuality)
        Return (smallest, smallestQuality)
    End Function

    Private Function EncodeJpeg(bitmap As Bitmap, encoder As ImageCodecInfo, quality As Long) As Byte()
        Using params As New EncoderParameters(1)
            params.Param(0) = New EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality)
            Using ms As New MemoryStream()
                bitmap.Save(ms, encoder, params)
                Return ms.ToArray()
            End Using
        End Using
    End Function

    ''' <summary>透過を白背景に合成して指定寸法の Bitmap に描く。</summary>
    Private Function RenderBitmap(source As Image, targetSize As Size) As Bitmap
        Dim bitmap As New Bitmap(targetSize.Width, targetSize.Height, PixelFormat.Format24bppRgb)
        Using g As Graphics = Graphics.FromImage(bitmap)
            g.Clear(Color.White)
            g.InterpolationMode = InterpolationMode.HighQualityBicubic
            g.SmoothingMode = SmoothingMode.HighQuality
            g.PixelOffsetMode = PixelOffsetMode.HighQuality
            g.DrawImage(source, 0, 0, targetSize.Width, targetSize.Height)
        End Using
        Return bitmap
    End Function

    ''' <summary>バイト列の SHA-256 (16進小文字)。元ファイル不変の照合用 (hub452)。</summary>
    Public Function ComputeContentHash(bytes As Byte()) As String
        If bytes Is Nothing Then Return String.Empty
        Return Convert.ToHexString(Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant()
    End Function

    ''' <summary>
    ''' 元ファイルが指紋取得時から変わっていないか (サイズ・更新時刻・内容ハッシュ)。
    ''' 読み取り自体に失敗した場合は「不変を確認できない」として False。
    ''' </summary>
    Public Function VerifyOriginalUnchanged(imagePath As String, expectedHash As String,
                                            expectedLength As Long, expectedWriteUtc As DateTime) As Boolean
        Try
            Dim info As New FileInfo(imagePath)
            If Not info.Exists Then Return False
            If info.Length <> expectedLength Then Return False
            If info.LastWriteTimeUtc <> expectedWriteUtc Then Return False
            Return ComputeContentHash(File.ReadAllBytes(imagePath)) = expectedHash
        Catch
            Return False
        End Try
    End Function

    Public Function ContentTypeForExtension(extension As String) As String
        Select Case If(extension, String.Empty).ToLowerInvariant()
            Case ".jpg", ".jpeg" : Return "image/jpeg"
            Case ".gif" : Return "image/gif"
            Case ".webp" : Return "image/webp"
            Case Else : Return "image/png"
        End Select
    End Function

End Module
