Imports System.IO
Imports System.Threading.Tasks

''' <summary>
''' VRChat が PNG を書き終えたかを判定するヘルパー。
''' 排他オープンが成功し、かつファイルサイズが2回連続で一致したら書き込み完了とみなす。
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
                If currentSize = lastSize AndAlso currentSize > 0 Then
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
