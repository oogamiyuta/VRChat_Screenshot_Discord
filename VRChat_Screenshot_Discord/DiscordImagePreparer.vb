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
''' </summary>
Public Class PreparedImage
    Public Property Bytes As Byte()
    Public Property FileName As String = String.Empty
    Public Property ContentType As String = "image/png"
    Public Property WasConverted As Boolean = False
    Public Property Width As Integer = 0
    Public Property Height As Integer = 0
End Class

Public Module DiscordImagePreparer

    ''' <summary>Discord の1ファイルあたり添付上限 (既存UIの「10MB圧縮」と同じ)。</summary>
    Public Const DiscordFileSizeLimitBytes As Long = 10L * 1024L * 1024L

    Private Const MinQuality As Long = 10
    Private Const MaxQuality As Long = 100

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

        If Not compressionEnabled OrElse originalBytes.LongLength <= limitBytes Then
            Return New PreparedImage With {
                .Bytes = originalBytes,
                .FileName = originalName,
                .ContentType = ContentTypeForExtension(Path.GetExtension(originalName)),
                .WasConverted = False}
        End If

        Using source As Image = Image.FromFile(imagePath)
            Dim best As Byte() = Nothing
            Dim bestSize As New Size(source.Width, source.Height)

            For Each scale In ScaleSteps()
                Dim targetSize As Size = ScaledSize(source.Width, source.Height, scale)
                Using bitmap As Bitmap = RenderBitmap(source, targetSize)
                    Dim candidate As Byte() = EncodeJpegBestQuality(bitmap, limitBytes)
                    If candidate IsNot Nothing AndAlso
                       (best Is Nothing OrElse candidate.LongLength < best.LongLength) Then
                        best = candidate
                        bestSize = targetSize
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
                    .WasConverted = False}
            End If

            Return New PreparedImage With {
                .Bytes = best,
                .FileName = Path.ChangeExtension(originalName, ".jpg"),
                .ContentType = "image/jpeg",
                .WasConverted = True,
                .Width = bestSize.Width,
                .Height = bestSize.Height}
        End Using
    End Function

    ''' <summary>
    ''' 上限以下に収まる最高品質の JPEG を二分探索で探す。
    ''' 最低品質でも収まらない場合は、その最低品質の結果を返す
    ''' (呼び出し側が縮小して再試行する)。
    ''' </summary>
    Private Function EncodeJpegBestQuality(bitmap As Bitmap, limitBytes As Long) As Byte()
        Dim encoder As ImageCodecInfo = ImageCodecInfo.GetImageEncoders().
            FirstOrDefault(Function(c) c.FormatID = ImageFormat.Jpeg.Guid)
        If encoder Is Nothing Then Return Nothing

        Dim low As Long = MinQuality
        Dim high As Long = MaxQuality
        Dim bestFit As Byte() = Nothing
        Dim smallest As Byte() = Nothing

        While low <= high
            Dim mid As Long = (low + high) \ 2
            Dim encoded As Byte() = EncodeJpeg(bitmap, encoder, mid)
            If smallest Is Nothing OrElse encoded.LongLength < smallest.LongLength Then
                smallest = encoded
            End If
            If encoded.LongLength <= limitBytes Then
                bestFit = encoded
                low = mid + 1
            Else
                high = mid - 1
            End If
        End While

        Return If(bestFit, smallest)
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

    Public Function ContentTypeForExtension(extension As String) As String
        Select Case If(extension, String.Empty).ToLowerInvariant()
            Case ".jpg", ".jpeg" : Return "image/jpeg"
            Case ".gif" : Return "image/gif"
            Case ".webp" : Return "image/webp"
            Case Else : Return "image/png"
        End Select
    End Function

End Module
