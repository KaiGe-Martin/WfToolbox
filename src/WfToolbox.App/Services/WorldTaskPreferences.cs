namespace WfToolbox.App.Services;

public partial class WorldStateService
{
    public static readonly string[] InvasionCategories = ["电磁力场装置","爆燃喷射器","突变原聚合物","Forma","武器部件","Alad V 坐标","奥罗金催化剂","奥罗金反应堆","特殊功能槽连接器"];
    public static string RewardCategory(string path)
    {
        var leaf = path.Split('/').Last();
        if (path.Contains("/WeaponParts/") || path.Contains("/Weapons/")) return "武器部件";
        if (leaf.Contains("Forma")) return "Forma";
        return leaf switch {
            "EnergyComponent" => "电磁力场装置", "ChemComponent" => "爆燃喷射器", "BioComponent" => "突变原聚合物",
            "InfestedAladCoordinate" => "Alad V 坐标", "OrokinCatalystBlueprint" => "奥罗金催化剂",
            "OrokinReactorBlueprint" => "奥罗金反应堆","UtilityUnlockerBlueprint" or "UtilitySlotUnlockerBlueprint" => "特殊功能槽连接器", _ => "" };
    }

    private static readonly string[] CircuitFrames = "Excalibur Trinity Ember Loki Mag Rhino Ash Frost Nyx Saryn Vauban Nova Nekros Valkyr Oberon Hydroid Mirage Limbo Mesa Chroma Atlas Ivara Inaros Titania Nidus Octavia Harrow Gara Khora Revenant Garuda Baruuk Hildryn".Split(' ');
    private static readonly string[] CircuitWeapons = "Braton Lato Skana Paris Kunai Boar Gammacor Angstrum Gorgon Anku Bo Latron Furis Furax Strun Lex Magistar Boltor Bronco CeramicDagger Torid DualToxocyst DualIchor Miter Atomos AckAndBrunt Soma Vasto NamiSolo Burston Zylok Sibear Dread Despair Hate Dera Sybaris Cestra Sicarus Okina Vectis Stug Ballistica Destreza Obex".Split(' ');
    private string CircuitName(string key) => TaskName(new string(key.Replace("AckAndBrunt","AckBrunt").Where(char.IsAsciiLetterOrDigit).ToArray()));
    public IEnumerable<string[]> CircuitWeeks(bool steel) =>
        (steel ? CircuitWeapons : CircuitFrames).Chunk(steel ? 5 : 3).Select(week=>week.Select(CircuitName).ToArray());

    // 顺序对应用户提供的三张效率表；同档未指名的生存、中断列在指定节点之后。
    public static (string Tier,int Order) ArbitrationGrade(string planet,string mission,string faction)
    {
        string key = planet+mission;
        string factionKey = planet+(faction=="FC_INFESTATION" ? "I" : faction=="FC_GRINEER" ? "G" : "")+mission;
        string[][] ranks = Grades;
        for(int i=0;i<ranks.Length;i++)
        {
            int index=Array.IndexOf(ranks[i],factionKey);
            if (index<0) index=Array.IndexOf(ranks[i],key);
            if(index>=0)return (i==0?"S":i==1?"A+":"A",i*100+index);
        }
        return mission.Contains("生存") || mission=="中断" ? ("S",90) : ("",999);
    }

    private static readonly string[][] Grades = [
            ["木星拦截","火星拦截","火星镜像防御","火卫二镜像防御","金星拦截","阋神星拦截"],
            ["地球I防御","金星I防御","谷神星I防御","火星I防御","火星G防御","木星防御","谷神星拦截","水星拦截"],
            ["虚空防御","天王星防御","阋神星防御","火卫二防御","欧罗巴防御","金星防御","土星G防御","赛德娜G防御","欧罗巴I防御","冥王星防御","欧罗巴拦截"]
        ];
}
