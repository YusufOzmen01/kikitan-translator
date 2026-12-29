using BuildSoft.VRChat.Osc;
using BuildSoft.VRChat.Osc.Chatbox;
using KikitanTranslator.Utility;
using Serilog;

namespace KikitanTranslator.Base.Outputs;

public class Chatbox : IOutput
{
    public Chatbox() => OscConnectionSettings.SendPort = AppConfig.ConfigObject.OscPort;
    
    public void Send(string recognized, string translated, bool final)
    {
        try
        {
            OscChatbox.SetIsTyping(!final);
            if (!final && !AppConfig.ConfigObject.SendWithoutWaitingForFinish) return;
            
            // On its own line, the original text keeps its own direction
            var separator = translated != "" && RtlText.ContainsRtl(translated + recognized) ? "\n" : " ";
            var message = AppConfig.ConfigObject.SpeechToTextOnly ? recognized
                : AppConfig.ConfigObject.TranslationOnly ? translated
                : $"{translated}{separator}({recognized})";
            OscChatbox.SendMessage(RtlText.ToDisplayOrder(message), true);
            Log.Debug($"[OSC]  Chatbox send completed: port={AppConfig.ConfigObject.OscPort}, final={final}, sourceChars={recognized.Length}, translationChars={translated.Length}");
        } catch (Exception e)
        {
            Log.Error($"[OSC]  Error sending OSC message! Reason: {e}");
        }
    }

    public bool IsDelayed() => true;
}