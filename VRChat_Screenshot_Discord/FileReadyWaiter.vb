Imports System.IO
Imports System.Threading.Tasks

''' <summary>
''' VRChat が PNG を書き終えたかを判定するヘルパー。
''' 排他オープンが成功し、ファイルサイズが2回連続で一致し、かつ
''' PNG の終端 (IEND チャンク) まで書き切れていたら書き込み完了とみなす
''' (decision15: 書き込み途中の破損 PNG を送らない)。
''' </summary>
Public Module FileReadyWaiter

    ''' <summary>
    ''' ファイルの書き込み完了を非同期で待つ。
    ''' </summary>
    ''' <param name="path">対象ファイルのフルパス</param>
    ''' <param name="timeoutMilliseconds">最大待機時間（ミリ秒）</param>
    ''' <returns>書き込みが完了したら True、タイムアウトしたら False</returns>
    Public Async Function WaitForFileReadyAsync(path As String,
                                                Optional timeoutMilliseconds As Integer = 10000) As Task(Of Boolean)
        Const intervalMilliseconds As Integer = 300
        Dim waited As Integer = 0
        Dim lastSize As Long = -1

        While waited < timeoutMilliseconds
            If IsFileReadableExclusive(path) Then
                Dim currentSize As Long = New FileInfo(path).Length
                If currentSize = lastSize AndAlso currentSize > 0 AndAlso IsPngComplete(path) Then
                    Return True
                End If
                lastSize = currentSize
            Else
                lastSize = -1
            End If

            Await Task.Delay(intervalMilliseconds)
            waited += intervalMilliseconds
        End While

        Return False
    End Function

    ''' <summary>
    ''' PNG の終端 (IEND チャンク) まで書き切れているか調べる。
    ''' サイズ安定だけでは、書き込みが一時停止した破損 PNG を送ってしまうため、
    ''' 末尾 12 バイトが IEND チャンクであることまで確認する。
    ''' PNG でないファイルは従来どおりサイズ安定のみで判定する (True)。
    ''' </summary>
    Public Function IsPngComplete(path As String) As Boolean
        Try
            Using fs As New FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                If fs.Length < 20 Then Return False
                Dim header(7) As Byte
                fs.ReadExactly(header, 0, 8)
                Dim pngSignature As Byte() = {&H89, &H50, &H4E, &H47, &HD, &HA, &H1A, &HA}
                For i As Integer = 0 To 7
                    If header(i) <> pngSignature(i) Then Return True ' PNG以外は対象外
                Next
                ' IEND チャンク: 長さ(0) + "IEND" + CRC(AE 42 60 82) の12バイトで終わる
                Dim tail(11) As Byte
                fs.Seek(-12, SeekOrigin.End)
                fs.ReadExactly(tail, 0, 12)
                Dim iend As Byte() = {0, 0, 0, 0, &H49, &H45, &H4E, &H44, &HAE, &H42, &H60, &H82}
                For i As Integer = 0 To 11
                    If tail(i) <> iend(i) Then Return False
                Next
                Return True
            End Using
        Catch
            Return False
        End Try
    End Function

    ''' <summary>
    ''' ファイルを排他モードで開けるか（＝他のプロセスが書き込み中でないか）を調べる。
    ''' </summary>
    Private Function IsFileReadableExclusive(path As String) As Boolean
        Try
            Using fs As New FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)
                Return True
            End Using
        Catch ex As IOException
            Return False
        Catch ex As UnauthorizedAccessException
            Return False
        End Try
    End Function

End Module
