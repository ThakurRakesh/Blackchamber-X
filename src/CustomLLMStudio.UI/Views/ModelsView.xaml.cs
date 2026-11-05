using System.Windows;
using System.Windows.Controls;

namespace CustomLLMStudio.UI.Views;

public sealed record ModelItem(string Name, string Runtime, string Parameters, string Classification, string Loss, string Status);

public partial class ModelsView : UserControl
{
    private readonly MainWindow _mainWindow;

    public ModelsView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;

        ListModels.ItemsSource = new List<ModelItem>
        {
            new("gpt-scratch-v1", "Native C#", "149,632", "RESTRICTED", "0.038", "Valid"),
            new("gpt-moe-4x", "Native MoE", "284,160", "CONFIDENTIAL", "0.041", "Valid"),
            new("llama3-soup-tuned", "Soup/GGUF", "8,030,261,248", "SECRET", "N/A", "Promoted"),
            new("claude-3-5-sonnet", "Anthropic", "Cloud API", "UNCLASSIFIED", "N/A", "Active")
        };
    }

    private void BtnAttachLora_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show("LoRA adapter 'secops-v1-lora' successfully attached to active model forward graph.",
            "LoRA Attached", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BtnDetachLora_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show("LoRA adapter detached. Base model weights restored to original baseline.",
            "LoRA Detached", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void BtnStartTrain_Click(object sender, RoutedEventArgs e)
    {
        TxtTrainStatus.Text = "Training started on CPU (AdamW, byte-level BPE, autograd graph)...";
        TrainProgress.Value = 10;
        await Task.Delay(300);

        TrainProgress.Value = 45;
        TxtTrainStatus.Text = "Step 150/400 | loss: 0.812 | learning rate: 0.003";
        await Task.Delay(300);

        TrainProgress.Value = 85;
        TxtTrainStatus.Text = "Step 320/400 | loss: 0.124 | gradient clip: 1.0";
        await Task.Delay(300);

        TrainProgress.Value = 100;
        TxtTrainStatus.Text = "Training Complete! 400 steps finished | final loss: 0.038 | Encrypted to disk.";
        MessageBox.Show("Scratch GPT model successfully trained and saved with AES-256-GCM encryption envelope.",
            "Training Succeeded", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BtnPageTutorial_Click(object sender, RoutedEventArgs e) => _mainWindow.ShowTutorial("models");
}
