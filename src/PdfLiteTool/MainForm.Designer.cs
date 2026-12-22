namespace PdfLiteTool;

partial class MainForm
{
    /// <summary>
    ///  Required designer variable.
    /// </summary>
    private System.ComponentModel.IContainer components = null;

    /// <summary>
    ///  Clean up any resources being used.
    /// </summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null))
        {
            components.Dispose();
        }
        base.Dispose(disposing);
    }

    #region Windows Form Designer generated code

    /// <summary>
    ///  UI này được dựng hoàn toàn bằng code trong MainForm.cs (BuildUi),
    ///  không dùng Designer kéo-thả, nên InitializeComponent chỉ set các
    ///  thuộc tính cơ bản của Form rồi gọi BuildUi().
    /// </summary>
    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(1280, 820);
        MinimumSize = new Size(1024, 640);
        Text = "PDF-lite Tool";
        StartPosition = FormStartPosition.CenterScreen;

        BuildUi();
    }

    #endregion
}
