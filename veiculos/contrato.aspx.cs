using System;
using System.Collections.Generic;
using System.Linq;
using System.Web;
using System.Web.UI;
using System.Web.UI.WebControls;
using System.Data.SqlClient;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Configuration;
using System.Web.Services;

public partial class veiculos_contrato : System.Web.UI.Page
{
    private const string TabelaContratosBI = "APP.dbo.veiculos_contrato_venda";
    private const string MarcaContrato = "Fiat";
    private const int DiasMaximosBI = 32;
    private const int DiasMaximosConsulta = 370;
    private const int TimeoutConsultaSegundos = 60;
    private const int LimiteLinhasConsulta = 750;
    private const int MilissegundosConsultaLenta = 2500;

    private int ContratoEdicaoCarregado
    {
        get
        {
            int contrato;
            return Int32.TryParse(Convert.ToString(ViewState["ContratoEdicaoCarregado"]), out contrato) ? contrato : 0;
        }
        set { ViewState["ContratoEdicaoCarregado"] = value; }
    }

    protected void Page_Load(object sender, EventArgs e)
    {
        if (Session["usuario"] == null || Session["usuario"].ToString().Equals(""))
        {
            Response.Redirect("./loginAppcontrato.aspx", false);
            Context.ApplicationInstance.CompleteRequest();
            return;
        }
        else
        {
            lblUsuario.Text = Session["usuario"].ToString();
            lblPerfil.Text = Session["usuario_codigo"] == null ? "-" : Session["usuario_codigo"].ToString();
        }
        if (txtDtFinalVU.Text.Length == 0 && txtDtInicialVU.Text.Length == 0)
        {
            txtDtInicialVU.Text = DateTime.Now.AddDays(-2).ToShortDateString();
            txtDtFinalVU.Text = DateTime.Now.ToShortDateString();
        }
        if (txtDtFinalVN.Text.Length == 0 && txtDtInicialVN.Text.Length == 0)
        {
            txtDtInicialVN.Text = DateTime.Now.AddDays(-2).ToShortDateString();
            txtDtFinalVN.Text = DateTime.Now.ToShortDateString();
        }
        if (txtDtFinalVD.Text.Length == 0 && txtDtInicialVD.Text.Length == 0)
        {
            txtDtInicialVD.Text = DateTime.Now.AddDays(-2).ToShortDateString();
            txtDtFinalVD.Text = DateTime.Now.ToShortDateString();
        }

        InicializarPeriodoBI();
        if (!IsPostBack)
        {
            CarregarBI();
        }
        auditoriaHtml = DeveMontarAuditoriaContrato()
            ? MontarHtmlAuditoriaContrato()
            : "<div class='contract-audit-empty'>Auditoria preservada para a aba BI. Abra o BI ou consulte um histórico para atualizar os indicadores.</div>";
        if (String.IsNullOrEmpty(historicoHtml))
        {
            historicoHtml = "<div class='contract-audit-empty'>Informe o ID de um contrato para consultar o histórico de alterações e ocorrências.</div>";
        }

    }
    public string tabela;
    public string tabelaVU;
    public string tabelaVD;
    public string biHtml;
    public string auditoriaHtml;
    public string historicoHtml;

    private static readonly CultureInfo CulturaBrasil = new CultureInfo("pt-BR");

    public class ClienteDealernetContrato
    {
        public string Cliente { get; set; }
        public string Email { get; set; }
        public string Endereco { get; set; }
        public string Bairro { get; set; }
        public string UF { get; set; }
        public string CEP { get; set; }
        public string Nascimento { get; set; }
        public string Cidade { get; set; }
        public string CpfCnpj { get; set; }
    }

    [WebMethod(EnableSession = true)]
    public static List<ClienteDealernetContrato> ConsultarClienteDealernet(string cpf)
    {
        HttpContext contexto = HttpContext.Current;
        if (contexto == null || contexto.Session == null || contexto.Session["usuario"] == null || contexto.Session["usuario"].ToString().Trim().Length == 0)
        {
            throw new InvalidOperationException("Sessão expirada. Entre novamente no sistema para consultar o CPF/CNPJ.");
        }

        string documento = NormalizarDocumentoDealernet(cpf);
        if (!DocumentoDealernetConsultaValido(documento))
        {
            throw new ArgumentException("Informe um CPF com 11 números ou CNPJ com 14 caracteres para consultar.");
        }

        List<ClienteDealernetContrato> clientes = new List<ClienteDealernetContrato>();
        string connectionString = ConfigurationManager.ConnectionStrings["GrupoBali_DealernetWFConnectionString"].ConnectionString;

        using (SqlConnection con = new SqlConnection(connectionString))
        using (SqlCommand cmd = new SqlCommand(@"
            SELECT TOP 10
                p.Pessoa_DocIdentificador AS CpfCnpj,
                p.Pessoa_Nome AS Cliente,
                p.Pessoa_Email AS Email,
                pe.PessoaEndereco_Logradouro AS Endereco,
                pe.PessoaEndereco_Bairro AS Bairro,
                pe.PessoaEndereco_EstadoCod AS UF,
                pe.PessoaEndereco_CEP AS CEP,
                CONVERT(VARCHAR, p.Pessoa_DataNascimentoFundacao, 103) AS Nascimento,
                'BRASÍLIA' AS Cidade
            FROM dbo.Pessoa p
            INNER JOIN dbo.PessoaEndereco pe ON pe.Pessoa_Codigo = p.Pessoa_Codigo
            WHERE p.Pessoa_DocIdentificador = @cpf
            ORDER BY CASE WHEN ISNULL(pe.PessoaEndereco_Status, 0) = 1 THEN 0 ELSE 1 END,
                     pe.PessoaEndereco_Codigo DESC;", con))
        {
            cmd.CommandTimeout = 30;
            cmd.Parameters.Add("@cpf", SqlDbType.VarChar, 20).Value = documento;
            con.Open();
            using (SqlDataReader reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    clientes.Add(new ClienteDealernetContrato
                    {
                        CpfCnpj = ValorDealernet(reader, "CpfCnpj"),
                        Cliente = ValorDealernet(reader, "Cliente"),
                        Email = ValorDealernet(reader, "Email"),
                        Endereco = ValorDealernet(reader, "Endereco"),
                        Bairro = ValorDealernet(reader, "Bairro"),
                        UF = ValorDealernet(reader, "UF"),
                        CEP = ValorDealernet(reader, "CEP"),
                        Nascimento = ValorDealernet(reader, "Nascimento"),
                        Cidade = ValorDealernet(reader, "Cidade")
                    });
                }
            }
        }

        return clientes;
    }

    private static string NormalizarDocumentoDealernet(string valor)
    {
        StringBuilder documento = new StringBuilder();
        foreach (char c in Convert.ToString(valor ?? ""))
        {
            if (Char.IsLetterOrDigit(c))
            {
                documento.Append(Char.ToUpperInvariant(c));
            }
        }
        return documento.ToString();
    }

    private static bool DocumentoDealernetConsultaValido(string documento)
    {
        if (documento.Length == 11) return documento.All(Char.IsDigit);
        if (documento.Length == 14) return documento.All(Char.IsLetterOrDigit) && Char.IsDigit(documento[12]) && Char.IsDigit(documento[13]);
        return false;
    }

    private static string ValorDealernet(SqlDataReader reader, string coluna)
    {
        object valor = reader[coluna];
        return valor == DBNull.Value ? "" : Convert.ToString(valor).Trim();
    }

    private void ExibirAlerta(string mensagem)
    {
        string texto = HttpUtility.JavaScriptStringEncode(mensagem);
        string script = "(window.BaliContractToast ? window.BaliContractToast('" + texto + "', 'warning') : alert('" + texto + "'));";
        ScriptManager.RegisterStartupScript(this, this.GetType(), Guid.NewGuid().ToString("N"), script, true);
    }

    private bool PostbackDoControle(Control controle)
    {
        return controle != null && Request.Form[controle.UniqueID] != null;
    }

    private bool DeveMontarAuditoriaContrato()
    {
        return !IsPostBack
            || TabContainerProcesso.ActiveTabIndex == 0
            || PostbackDoControle(btnAtualizarBI)
            || PostbackDoControle(btnConsultarHistoricoContrato);
    }

    private string UsuarioAtual()
    {
        return Session["usuario"] == null ? "sem usuario" : Session["usuario"].ToString();
    }

    private string LimparLog(string valor)
    {
        string texto = (valor ?? "").Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
        while (texto.Contains("  "))
        {
            texto = texto.Replace("  ", " ");
        }
        return texto.Length > 1200 ? texto.Substring(0, 1200) + "...(truncado)" : texto;
    }

    private void RegistrarContratoOperacao(string acao, string detalhe, string dadosAntes = "", string dadosDepois = "")
    {
        try
        {
            string pasta = Server.MapPath("~/App_Data");
            Directory.CreateDirectory(pasta);
            string caminhoLog = Path.Combine(pasta, "contrato-operacoes.log");
            RotacionarLogContrato(caminhoLog);
            string contexto = "";
            try
            {
                contexto = "Pagina=" + Request.AppRelativeCurrentExecutionFilePath + "; IP=" + Request.UserHostAddress + "; ";
            }
            catch
            {
            }

            string linha = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CulturaBrasil)
                + "\t" + MarcaContrato
                + "\t" + LimparLog(UsuarioAtual())
                + "\t" + LimparLog(acao)
                + "\t" + LimparLog(contexto + detalhe);

            File.AppendAllText(caminhoLog, linha + Environment.NewLine, Encoding.UTF8);
            string detalheCompleto = contexto + detalhe;
            ContratoAuditoria.Registrar(
                MarcaContrato,
                ContratoAuditoria.ExtrairCampoDetalhe(detalheCompleto, "Tipo"),
                ContratoAuditoria.ExtrairCampoDetalhe(detalheCompleto, "Contrato"),
                Convert.ToString(Session["id"] ?? ""),
                UsuarioAtual(),
                Request.UserHostAddress ?? "",
                Request.RawUrl ?? "",
                acao,
                detalheCompleto,
                dadosAntes,
                dadosDepois);
        }
        catch
        {
        }
    }

    private void RotacionarLogContrato(string caminhoLog)
    {
        try
        {
            if (!File.Exists(caminhoLog)) return;
            FileInfo arquivo = new FileInfo(caminhoLog);
            if (arquivo.Length <= 5 * 1024 * 1024) return;

            string pasta = Path.GetDirectoryName(caminhoLog);
            string destino = Path.Combine(pasta, "contrato-operacoes-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".log");
            File.Move(caminhoLog, destino);
        }
        catch
        {
        }
    }

    private string DetalheContratoNovo(string tipo)
    {
        return "Tipo=" + tipo
            + "; Cliente=" + txtCliente.Text
            + "; CPF/CNPJ=" + MascararDocumentoLog(txtCPFCNPJ.Text)
            + "; Chassi/Placa=" + txtChassiPlaca.Text
            + "; Modelo=" + txtModelo.Text
            + "; Vendedor=" + ddlVendedor.Text
            + "; Valor=" + txtValoVeiculo.Text;
    }

    private string DetalheContratoEdicao()
    {
        return "Contrato=" + txtContrato.Text
            + "; Cliente=" + txtEdCliente.Text
            + "; CPF/CNPJ=" + MascararDocumentoLog(txtEdCPF.Text)
            + "; Chassi/Placa=" + txtEdChassi.Text
            + "; Modelo=" + txtEdModelo.Text
            + "; Vendedor=" + txtEdVendedor.Text
            + "; Valor=" + txtEdValorVeic.Text;
    }

    private string MascararDocumentoLog(string valor)
    {
        string documento = SomenteLetrasNumeros(valor).ToUpperInvariant();
        if (documento.Length == 0) return "";
        if (documento.Length <= 4) return "****";
        return "****" + documento.Substring(documento.Length - 4);
    }

    private void RegistrarValidacaoContrato(string acao, string detalheContrato, string mensagem)
    {
        RegistrarContratoOperacao(acao, detalheContrato + "; Pendencias=" + (mensagem ?? "").Replace("\n", " | "));
    }

    private bool RetornoProcedureDuplicidade(string obs, string codigo)
    {
        return String.Equals(obs, "N", StringComparison.OrdinalIgnoreCase) && !String.IsNullOrEmpty(codigo);
    }

    private string MensagemDuplicidadeProcedure(string codigo)
    {
        return "Possível duplicidade: já existe um contrato semelhante. Código: " + codigo + ". Confira CPF/CNPJ, chassi/placa, modelo e valor antes de tentar gravar novamente.";
    }

    private string MensagemErroProcedure(string obs, string codigo)
    {
        string retorno = ResumirRetornoBanco(obs);
        string contrato = String.IsNullOrEmpty(codigo) ? "sem código" : LimparLog(codigo);
        return "Não foi possível gravar o contrato. O banco retornou: " + retorno + " (" + contrato + "). Confira campos obrigatórios, valores, vendedor e tente novamente.";
    }

    private string ResumirRetornoBanco(string retorno)
    {
        string texto = LimparLog(retorno);
        if (String.IsNullOrEmpty(texto)) return "sem retorno";
        if (texto.Length > 180) return texto.Substring(0, 180) + "...";
        return texto;
    }

    private string CacheVersaoContrato(string area)
    {
        string chave = "contrato-cache-versao:" + MarcaContrato + ":" + area;
        object versao = HttpRuntime.Cache[chave];
        return versao == null ? "0" : versao.ToString();
    }

    private void InvalidarCachesContrato()
    {
        string versao = DateTime.Now.Ticks.ToString();
        HttpRuntime.Cache.Insert("contrato-cache-versao:" + MarcaContrato + ":consulta", versao, null, DateTime.Now.AddHours(6), System.Web.Caching.Cache.NoSlidingExpiration);
        HttpRuntime.Cache.Insert("contrato-cache-versao:" + MarcaContrato + ":bi", versao, null, DateTime.Now.AddHours(6), System.Web.Caching.Cache.NoSlidingExpiration);
    }

    private string NormalizarChave(string valor)
    {
        StringBuilder texto = new StringBuilder();
        foreach (char caractere in (valor ?? "").ToUpperInvariant())
        {
            if (Char.IsLetterOrDigit(caractere))
            {
                texto.Append(caractere);
            }
        }
        return texto.ToString();
    }

    private bool ExisteContratoSemelhante(string tipo, out string contratoEncontrado, out bool chassiDiferente)
    {
        contratoEncontrado = "";
        chassiDiferente = false;
        string cpf = NormalizarChave(txtCPFCNPJ.Text);
        string chassi = NormalizarChave(txtChassiPlaca.Text);
        string modelo = (txtModelo.Text ?? "").Trim().ToUpperInvariant();

        if (cpf.Length == 0 && chassi.Length == 0)
        {
            return false;
        }

        Veiculos vec = new Veiculos();
        try
        {
            vec.Conexao();
            using (SqlCommand oCmd = new SqlCommand())
            {
                oCmd.Connection = vec.oCon;
                oCmd.CommandTimeout = TimeoutConsultaSegundos;
                string chassiNormalizadoSql = "upper(replace(replace(replace(replace(isnull(chassiplaca, ''), ' ', ''), '-', ''), '.', ''), '/', ''))";
                oCmd.CommandText = @"select top 1 id, [data], cliente, modelo, vendedor, valorveiculo, chassiplaca
                                     from " + TabelaContratosBI + @"
                                     where [data] >= dateadd(day, -30, getdate())
                                       and tipo = @tipo
                                       and (
                                             (@chassi <> '' and " + chassiNormalizadoSql + @" = @chassi)
                                             or
                                             (@cpf <> '' and upper(replace(replace(replace(replace(isnull(cpfcnpj, ''), '.', ''), '-', ''), '/', ''), ' ', '')) = @cpf
                                              and @modelo <> '' and upper(ltrim(rtrim(isnull(modelo, '')))) = @modelo
                                              and abs(isnull(valorveiculo, 0) - @valor) <= 1)
                                            )
                                      order by case when @chassi <> '' and " + chassiNormalizadoSql + @" = @chassi then 0 else 1 end, [data] desc, id desc";
                oCmd.CommandType = CommandType.Text;
                oCmd.Parameters.Add("@tipo", SqlDbType.VarChar).Value = tipo ?? "";
                oCmd.Parameters.Add("@cpf", SqlDbType.VarChar).Value = cpf;
                oCmd.Parameters.Add("@chassi", SqlDbType.VarChar).Value = chassi;
                oCmd.Parameters.Add("@modelo", SqlDbType.VarChar).Value = modelo;
                oCmd.Parameters.Add("@valor", SqlDbType.Float).Value = Convert.ToDouble(LerMoeda(txtValoVeiculo.Text));

                using (SqlDataReader reader = oCmd.ExecuteReader())
                {
                    if (reader.Read())
                    {
                        string data = reader["data"] == DBNull.Value ? "" : Convert.ToDateTime(reader["data"]).ToString("dd/MM/yyyy");
                        decimal valor = reader["valorveiculo"] == DBNull.Value ? 0M : Convert.ToDecimal(reader["valorveiculo"]);
                        string chassiEncontrado = NormalizarChave(Convert.ToString(reader["chassiplaca"]));
                        chassiDiferente = chassi.Length > 0 && chassiEncontrado.Length > 0 && chassi != chassiEncontrado;
                        contratoEncontrado = "Contrato " + reader["id"]
                            + (data.Length > 0 ? ", data " + data : "")
                            + ", cliente " + Convert.ToString(reader["cliente"])
                            + ", modelo " + Convert.ToString(reader["modelo"])
                            + (chassiEncontrado.Length > 0 ? ", chassi/placa " + Convert.ToString(reader["chassiplaca"]) : "")
                            + ", vendedor " + Convert.ToString(reader["vendedor"])
                            + ", valor " + valor.ToString("C", CulturaBrasil);
                        return true;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            RegistrarContratoOperacao("ERRO_CONSULTA_DUPLICIDADE", ex.Message);
        }
        finally
        {
            vec.FecharConexao();
        }

        return false;
    }

    private bool ValidarChecklistFinalNovo(string tipo, out string mensagem)
    {
        List<string> erros = new List<string>();

        if (!chkConfereDocumento.Checked) erros.Add("Confirme que o documento do cliente foi conferido.");
        if (!chkConfereValores.Checked) erros.Add("Confirme que os valores foram conferidos.");
        if (!chkConferePagamento.Checked) erros.Add("Confirme que a forma de pagamento foi conferida.");

        string contratoSemelhante;
        bool chassiDiferente;
        if (erros.Count == 0 && ExisteContratoSemelhante(tipo, out contratoSemelhante, out chassiDiferente))
        {
            if (chassiDiferente)
            {
                RegistrarContratoOperacao("DUPLICIDADE_CHASSI_DIFERENTE_LIBERADA", "Contrato semelhante=" + contratoSemelhante + "; CPF/CNPJ=" + MascararDocumentoLog(txtCPFCNPJ.Text) + "; Chassi/Placa atual=" + txtChassiPlaca.Text + "; Tipo=" + tipo);
            }
            else if (!chkConfirmarDuplicidade.Checked)
            {
                erros.Add("Existe um contrato semelhante recente: " + contratoSemelhante + ". Se for uma nova compra legítima do mesmo cliente, marque a ciência de duplicidade para continuar.");
            }
            else
            {
                RegistrarContratoOperacao("DUPLICIDADE_CONFIRMADA", "Contrato semelhante=" + contratoSemelhante + "; CPF/CNPJ=" + MascararDocumentoLog(txtCPFCNPJ.Text) + "; Chassi/Placa=" + txtChassiPlaca.Text + "; Tipo=" + tipo);
            }
        }

        if (erros.Count > 0)
        {
            mensagem = "Revise antes de gravar:\n- " + String.Join("\n- ", erros.ToArray());
            return false;
        }

        mensagem = "";
        return true;
    }

    private Dictionary<string, string> CamposEdicao()
    {
        Dictionary<string, string> campos = new Dictionary<string, string>();
        campos["Cliente"] = txtEdCliente.Text;
        campos["Endereco"] = txtEdEndereco.Text;
        campos["CEP"] = txtEdCep.Text;
        campos["Bairro"] = txtEdBairro.Text;
        campos["Cidade"] = txtEdCidade.Text;
        campos["UF"] = txtEdUF.Text;
        campos["CPF/CNPJ"] = MascararDocumentoLog(txtEdCPF.Text);
        campos["RG/IE"] = txtEdRG.Text;
        campos["Data nascimento"] = txtEdNascimento.Text;
        campos["Telefone residencial"] = txtEdTelRes.Text;
        campos["Telefone comercial"] = txtEdComercial.Text;
        campos["Celular"] = txtEdCelular.Text;
        campos["Email"] = txtEdEmail.Text;
        campos["Marca"] = txtEdMarca.Text;
        campos["Modelo"] = txtEdModelo.Text;
        campos["Cor externa"] = txtEdCorExt.Text;
        campos["Chassi/Placa"] = txtEdChassi.Text;
        campos["Ano/modelo"] = txtEdAnomodelo.Text;
        campos["Opcionais"] = txtEdOpcionais.Text;
        campos["Financeira"] = txtEdFinanceira.Text;
        campos["Valor veículo"] = txtEdValorVeic.Text;
        campos["Taxas"] = txtEdTAXAS.Text;
        campos["Entrada"] = txtEdEntrada.Text;
        campos["Formas pagamento"] = txtEdFormasPagamento.Text;
        campos["Avaliação usada"] = txtEdValorUSADO.Text;
        campos["Modelo/marca usado"] = txtEdModMarcaUSADO.Text;
        campos["Ano/modelo usado"] = txtEdAnoMOdUSADO.Text;
        campos["Placa usado"] = txtEdPlacaUSADO.Text;
        campos["Valor utilizado avaliação"] = txtEdVALORUSADOAVAILACAO.Text;
        campos["Quitação"] = txtEdQuitacao.Text;
        campos["Saldo avaliação"] = txtEdSaldoAvaliacao.Text;
        campos["Financiamento"] = txtEdFinanciamento.Text;
        campos["Nº parcelas"] = txtEdNumeroParcelas.Text;
        campos["Valor parcela"] = txtEdValorParcela.Text;
        campos["Plano financiamento"] = txtEdPlanoFinanciamento.Text;
        campos["Cortesias"] = txtEdCortesias.Text;
        campos["Observações"] = txtEdObs.Text;
        campos["Vendedor"] = txtEdVendedor.Text;
        campos["Previsão"] = txtEdPrevisao.Text;
        campos["Modalidade"] = rbtnEdAVISTA.Checked ? "A vista" : (rbtnEdAprazo.Checked ? "Financiamento" : "");
        return campos;
    }

    private string MontarSnapshot(Dictionary<string, string> campos)
    {
        StringBuilder snapshot = new StringBuilder();
        foreach (KeyValuePair<string, string> campo in campos)
        {
            snapshot.Append(campo.Key).Append("=").Append(LimparLog(campo.Value)).Append("\n");
        }
        return snapshot.ToString();
    }

    private Dictionary<string, string> LerSnapshot(string snapshot)
    {
        Dictionary<string, string> campos = new Dictionary<string, string>();
        string[] linhas = (snapshot ?? "").Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string linha in linhas)
        {
            int posicao = linha.IndexOf("=");
            if (posicao > 0)
            {
                campos[linha.Substring(0, posicao)] = linha.Substring(posicao + 1);
            }
        }
        return campos;
    }

    private void GuardarSnapshotEdicao()
    {
        ViewState["ContratoSnapshot"] = MontarSnapshot(CamposEdicao());
    }

    private void LimparCamposEdicaoContrato()
    {
        TextBox[] campos = new TextBox[] {
            txtEdCliente, txtEdEndereco, txtEdCep, txtEdBairro, txtEdCidade, txtEdUF, txtEdCPF, txtEdRG,
            txtEdNascimento, txtEdTelRes, txtEdComercial, txtEdCelular, txtEdEmail, txtEdMarca, txtEdModelo,
            txtEdCorExt, txtEdChassi, txtEdAnomodelo, txtEdOpcionais, txtEdFinanceira, txtEdValorVeic,
            txtEdTAXAS, txtEdEntrada, txtEdFormasPagamento, txtEdValorUSADO, txtEdModMarcaUSADO,
            txtEdPlacaUSADO, txtEdAnoMOdUSADO, txtEdFinanciamento, txtEdNumeroParcelas, txtEdValorParcela,
            txtEdPlanoFinanciamento, txtEdCortesias, txtEdObs, txtEdPrevisao, txtEdVendedor,
            txtEdVALORUSADOAVAILACAO, txtEdQuitacao, txtEdSaldoAvaliacao
        };

        foreach (TextBox campo in campos)
        {
            if (campo != null) campo.Text = "";
        }

        rbtnEdAVISTA.Checked = false;
        rbtnEdAprazo.Checked = false;
        chkConfereEdicao.Checked = false;
        ViewState["ContratoSnapshot"] = null;
    }

    private void RegistrarHistoricoEdicao(string contrato)
    {
        Dictionary<string, string> anterior = LerSnapshot(Convert.ToString(ViewState["ContratoSnapshot"]));
        Dictionary<string, string> atual = CamposEdicao();
        List<string> mudancas = new List<string>();
        List<string> valoresAntes = new List<string>();
        List<string> valoresDepois = new List<string>();

        foreach (KeyValuePair<string, string> campo in atual)
        {
            string valorAnterior = anterior.ContainsKey(campo.Key) ? anterior[campo.Key] : "";
            string valorAtual = LimparLog(campo.Value);
            if (!String.Equals(valorAnterior, valorAtual, StringComparison.Ordinal))
            {
                mudancas.Add(campo.Key + " de [" + valorAnterior + "] para [" + valorAtual + "]");
                valoresAntes.Add(campo.Key + "=" + valorAnterior);
                valoresDepois.Add(campo.Key + "=" + valorAtual);
            }
        }

        if (mudancas.Count > 0)
        {
            RegistrarContratoOperacao(
                "EDICAO_ALTERACOES",
                "Contrato=" + contrato + "; Campos alterados=" + mudancas.Count + "; " + String.Join(" | ", mudancas.Take(60).ToArray()),
                String.Join(" | ", valoresAntes.Take(60).ToArray()),
                String.Join(" | ", valoresDepois.Take(60).ToArray()));
        }
        else
        {
            RegistrarContratoOperacao("EDICAO_SEM_ALTERACAO", "Contrato=" + contrato);
        }
    }

    private decimal LerMoeda(string valor)
    {
        string texto = (valor ?? "").Replace("R$", "").Trim().Replace(" ", "");
        if (texto.Length == 0) return 0M;

        decimal convertido;
        int ultimoPonto = texto.LastIndexOf(".");
        bool priorizarBrasil = texto.IndexOf(",") >= 0
            || (ultimoPonto >= 0 && texto.IndexOf(".") == ultimoPonto && texto.Length - ultimoPonto - 1 == 3);

        if (priorizarBrasil && decimal.TryParse(texto, NumberStyles.Number, CulturaBrasil, out convertido)) return convertido;
        if (decimal.TryParse(texto, NumberStyles.Number, CultureInfo.InvariantCulture, out convertido)) return convertido;
        if (decimal.TryParse(texto, NumberStyles.Number, CulturaBrasil, out convertido)) return convertido;

        throw new FormatException("Valor inválido: " + valor);
    }

    private string FormatarMoedaSistema(decimal valor)
    {
        return valor.ToString("0.00", CultureInfo.CurrentCulture);
    }

    private void NormalizarCampoMoeda(TextBox campo)
    {
        if (campo != null)
        {
            campo.Text = FormatarMoedaSistema(LerMoeda(campo.Text));
        }
    }

    private bool CampoVazio(string valor)
    {
        return (valor ?? "").Trim().Length == 0;
    }

    private bool TextoSelecionadoValido(string valor)
    {
        string texto = (valor ?? "").Trim();
        if (texto.Length == 0) return false;
        if (texto == "0" || texto == "-1") return false;
        return !texto.Equals("Selecione", StringComparison.OrdinalIgnoreCase)
            && !texto.Equals("Selecionar", StringComparison.OrdinalIgnoreCase);
    }

    private string SomenteDigitos(string valor)
    {
        StringBuilder digitos = new StringBuilder();
        foreach (char caractere in (valor ?? ""))
        {
            if (Char.IsDigit(caractere))
            {
                digitos.Append(caractere);
            }
        }
        return digitos.ToString();
    }

    private string SomenteLetrasNumeros(string valor)
    {
        StringBuilder texto = new StringBuilder();
        foreach (char caractere in (valor ?? ""))
        {
            if (Char.IsLetterOrDigit(caractere))
            {
                texto.Append(caractere);
            }
        }
        return texto.ToString();
    }

    private bool ChassiPlacaValido(string valor)
    {
        return SomenteLetrasNumeros(valor).Length >= 7;
    }

    private bool NumeroParcelasValido(string valor)
    {
        int parcelas;
        string digitos = SomenteDigitos(valor);
        return Int32.TryParse(digitos, out parcelas) && parcelas > 0 && parcelas <= 120;
    }

    private void NormalizarCep(TextBox campo)
    {
        if (campo == null) return;
        string digitos = SomenteDigitos(campo.Text);
        if (digitos.Length == 8)
        {
            campo.Text = digitos.Substring(0, 5) + "-" + digitos.Substring(5, 3);
        }
    }

    private void NormalizarCpfCnpj(TextBox campo)
    {
        if (campo == null) return;
        string digitos = SomenteDigitos(campo.Text);
        string documento = SomenteLetrasNumeros(campo.Text).ToUpperInvariant();
        if (digitos.Length == 11)
        {
            campo.Text = digitos.Substring(0, 3) + "." + digitos.Substring(3, 3) + "." + digitos.Substring(6, 3) + "-" + digitos.Substring(9, 2);
        }
        else if (documento.Length == 14)
        {
            campo.Text = documento.Substring(0, 2) + "." + documento.Substring(2, 3) + "." + documento.Substring(5, 3) + "/" + documento.Substring(8, 4) + "-" + documento.Substring(12, 2);
        }
    }

    private void NormalizarTelefone(TextBox campo)
    {
        if (campo == null) return;
        string digitos = SomenteDigitos(campo.Text);
        if (digitos.Length == 10)
        {
            campo.Text = "(" + digitos.Substring(0, 2) + ") " + digitos.Substring(2, 4) + "-" + digitos.Substring(6, 4);
        }
        else if (digitos.Length == 11)
        {
            campo.Text = "(" + digitos.Substring(0, 2) + ") " + digitos.Substring(2, 5) + "-" + digitos.Substring(7, 4);
        }
    }

    private void NormalizarChassiPlaca(TextBox campo)
    {
        if (campo == null) return;
        campo.Text = SomenteLetrasNumeros(campo.Text).ToUpperInvariant();
    }

    private void NormalizarTexto(TextBox campo)
    {
        if (campo == null) return;
        campo.Text = System.Text.RegularExpressions.Regex.Replace((campo.Text ?? "").Trim(), @"\s+", " ");
    }

    private void NormalizarFormatosNovo()
    {
        NormalizarTexto(txtCliente);
        NormalizarTexto(txtEndereco);
        NormalizarTexto(txtBairro);
        NormalizarTexto(txtCidade);
        NormalizarTexto(txtMarca);
        NormalizarTexto(txtModelo);
        NormalizarTexto(txtCorExterna);
        NormalizarTexto(txtFinanceira);
        NormalizarTexto(txtFormasPagamento);
        NormalizarTexto(txtModMarca);
        NormalizarTexto(txtAnoModelo);
        txtUF.Text = (txtUF.Text ?? "").Trim().ToUpperInvariant();
        txtEmail.Text = (txtEmail.Text ?? "").Trim().ToLowerInvariant();
        NormalizarCpfCnpj(txtCPFCNPJ);
        NormalizarCep(txtCEP);
        NormalizarTelefone(txtTelREsidencial);
        NormalizarTelefone(txtTelCom);
        NormalizarTelefone(txtCelular);
        NormalizarChassiPlaca(txtChassiPlaca);
        NormalizarChassiPlaca(txtPlacaVU);
    }

    private void NormalizarFormatosEdicao()
    {
        NormalizarTexto(txtEdCliente);
        NormalizarTexto(txtEdEndereco);
        NormalizarTexto(txtEdBairro);
        NormalizarTexto(txtEdCidade);
        NormalizarTexto(txtEdMarca);
        NormalizarTexto(txtEdModelo);
        NormalizarTexto(txtEdCorExt);
        NormalizarTexto(txtEdFinanceira);
        NormalizarTexto(txtEdFormasPagamento);
        NormalizarTexto(txtEdModMarcaUSADO);
        NormalizarTexto(txtEdAnoMOdUSADO);
        NormalizarTexto(txtEdVendedor);
        txtEdUF.Text = (txtEdUF.Text ?? "").Trim().ToUpperInvariant();
        txtEdEmail.Text = (txtEdEmail.Text ?? "").Trim().ToLowerInvariant();
        NormalizarCpfCnpj(txtEdCPF);
        NormalizarCep(txtEdCep);
        NormalizarTelefone(txtEdTelRes);
        NormalizarTelefone(txtEdComercial);
        NormalizarTelefone(txtEdCelular);
        NormalizarChassiPlaca(txtEdChassi);
        NormalizarChassiPlaca(txtEdPlacaUSADO);
    }

    private bool CpfCnpjValido(string valor)
    {
        string digitos = SomenteDigitos(valor);
        string documento = SomenteLetrasNumeros(valor).ToUpperInvariant();
        if (documento.Length == 11 && digitos.Length == 11) return CpfValido(digitos);
        if (documento.Length == 14) return CnpjValido(documento);
        return false;
    }

    private bool DigitosRepetidos(string digitos)
    {
        return digitos.Length > 0 && digitos.All(delegate(char caractere) { return caractere == digitos[0]; });
    }

    private bool CaracteresRepetidos(string texto)
    {
        return texto.Length > 0 && texto.All(delegate(char caractere) { return caractere == texto[0]; });
    }

    private int CalcularDigitoDocumento(string digitos, int[] pesos)
    {
        int soma = 0;
        for (int i = 0; i < pesos.Length; i++)
        {
            soma += (digitos[i] - '0') * pesos[i];
        }

        int resto = soma % 11;
        return resto < 2 ? 0 : 11 - resto;
    }

    private bool CpfValido(string digitos)
    {
        if (digitos.Length != 11 || DigitosRepetidos(digitos)) return false;
        int primeiro = CalcularDigitoDocumento(digitos, new int[] { 10, 9, 8, 7, 6, 5, 4, 3, 2 });
        int segundo = CalcularDigitoDocumento(digitos, new int[] { 11, 10, 9, 8, 7, 6, 5, 4, 3, 2 });
        return primeiro == digitos[9] - '0' && segundo == digitos[10] - '0';
    }

    private int ValorCaracterCnpj(char caractere)
    {
        if (caractere >= '0' && caractere <= '9') return caractere - '0';
        if (caractere >= 'A' && caractere <= 'Z') return ((int)caractere) - 48;
        return -1;
    }

    private int CalcularDigitoCnpj(string documento, int[] pesos)
    {
        int soma = 0;
        for (int i = 0; i < pesos.Length; i++)
        {
            int valor = ValorCaracterCnpj(documento[i]);
            if (valor < 0) return -1;
            soma += valor * pesos[i];
        }

        int resto = soma % 11;
        return resto < 2 ? 0 : 11 - resto;
    }

    private bool CnpjValido(string documento)
    {
        string cnpj = SomenteLetrasNumeros(documento).ToUpperInvariant();
        if (cnpj.Length != 14 || CaracteresRepetidos(cnpj)) return false;
        if (!Char.IsDigit(cnpj[12]) || !Char.IsDigit(cnpj[13])) return false;

        int primeiro = CalcularDigitoCnpj(cnpj.Substring(0, 12), new int[] { 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2 });
        int segundo = CalcularDigitoCnpj(cnpj.Substring(0, 12) + primeiro.ToString(), new int[] { 6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2 });
        return primeiro >= 0 && segundo >= 0 && primeiro == cnpj[12] - '0' && segundo == cnpj[13] - '0';
    }

    private bool CepValido(string valor)
    {
        return SomenteDigitos(valor).Length == 8;
    }

    private bool UfValida(string valor)
    {
        string uf = (valor ?? "").Trim().ToUpperInvariant();
        string[] siglas = new string[] { "AC", "AL", "AP", "AM", "BA", "CE", "DF", "ES", "GO", "MA", "MT", "MS", "MG", "PA", "PB", "PR", "PE", "PI", "RJ", "RN", "RS", "RO", "RR", "SC", "SP", "SE", "TO" };
        return siglas.Contains(uf);
    }

    private bool EmailValido(string valor)
    {
        string email = (valor ?? "").Trim();
        int arroba = email.IndexOf("@");
        int ultimoPonto = email.LastIndexOf(".");
        return email.IndexOf(" ") < 0 && arroba > 0 && ultimoPonto > arroba + 1 && ultimoPonto < email.Length - 1;
    }

    private bool DataValida(string valor)
    {
        DateTime data;
        return DateTime.TryParseExact((valor ?? "").Trim(), "dd/MM/yyyy", CulturaBrasil, DateTimeStyles.None, out data)
            && data.Date <= DateTime.Today
            && data.Date >= DateTime.Today.AddYears(-120);
    }

    private bool TentarLerDataBrasil(string valor, out DateTime data)
    {
        string texto = (valor ?? "").Trim();
        return DateTime.TryParseExact(texto, "dd/MM/yyyy", CulturaBrasil, DateTimeStyles.None, out data)
            || DateTime.TryParse(texto, CulturaBrasil, DateTimeStyles.None, out data);
    }

    private bool TelefoneValido(string valor)
    {
        string digitos = SomenteDigitos(valor);
        return digitos.Length >= 10 && digitos.Length <= 11 && !DigitosRepetidos(digitos);
    }

    private void ValidarValoresRelacionados(List<string> erros, decimal valorVeiculo, decimal entrada, decimal avaliacaoUsado, decimal avaliacaoUtilizada, decimal quitacao)
    {
        if (valorVeiculo > 0 && entrada > valorVeiculo) erros.Add("Entrada não pode ser maior que o valor do veículo.");
        if (avaliacaoUsado > 0 && avaliacaoUtilizada > avaliacaoUsado) erros.Add("Valor utilizado da avaliação não pode ser maior que a avaliação do usado.");
        if (avaliacaoUsado > 0 && quitacao > avaliacaoUsado) erros.Add("Quitação não pode ser maior que a avaliação do usado.");
    }

    private void ValidarFormatoOpcional(List<string> erros, string valor, Func<string, bool> validador, string mensagem)
    {
        if (!CampoVazio(valor) && !validador(valor))
        {
            erros.Add(mensagem);
        }
    }

    private void ValidarFormatosNovo(List<string> erros)
    {
        ValidarFormatoOpcional(erros, txtCPFCNPJ.Text, CpfCnpjValido, "CPF deve ter 11 números válidos ou CNPJ deve ter 14 caracteres válidos (numérico ou alfanumérico).");
        ValidarFormatoOpcional(erros, txtCEP.Text, CepValido, "CEP deve ter 8 números. Exemplo: 01001-000.");
        ValidarFormatoOpcional(erros, txtUF.Text, UfValida, "UF deve ser uma sigla brasileira válida. Exemplo: SP.");
        ValidarFormatoOpcional(erros, txtEmail.Text, EmailValido, "Informe um e-mail válido. Exemplo: cliente@email.com.");
        ValidarFormatoOpcional(erros, txtNascimento.Text, DataValida, "Data de nascimento deve estar no formato dd/mm/aaaa e não pode ser futura.");
        ValidarFormatoOpcional(erros, txtTelREsidencial.Text, TelefoneValido, "Telefone residencial deve ter DDD + número.");
        ValidarFormatoOpcional(erros, txtTelCom.Text, TelefoneValido, "Telefone comercial deve ter DDD + número.");
        ValidarFormatoOpcional(erros, txtCelular.Text, TelefoneValido, "Celular deve ter DDD + número.");
        ValidarFormatoOpcional(erros, txtPlacaVU.Text, ChassiPlacaValido, "Placa do usado deve ter pelo menos 7 letras ou números quando preenchida.");
    }

    private void ValidarFormatosEdicao(List<string> erros)
    {
        ValidarFormatoOpcional(erros, txtEdCPF.Text, CpfCnpjValido, "CPF deve ter 11 números válidos ou CNPJ deve ter 14 caracteres válidos (numérico ou alfanumérico).");
        ValidarFormatoOpcional(erros, txtEdCep.Text, CepValido, "CEP deve ter 8 números. Exemplo: 01001-000.");
        ValidarFormatoOpcional(erros, txtEdUF.Text, UfValida, "UF deve ser uma sigla brasileira válida. Exemplo: SP.");
        ValidarFormatoOpcional(erros, txtEdEmail.Text, EmailValido, "Informe um e-mail válido. Exemplo: cliente@email.com.");
        ValidarFormatoOpcional(erros, txtEdNascimento.Text, DataValida, "Data de nascimento deve estar no formato dd/mm/aaaa e não pode ser futura.");
        ValidarFormatoOpcional(erros, txtEdTelRes.Text, TelefoneValido, "Telefone residencial deve ter DDD + número.");
        ValidarFormatoOpcional(erros, txtEdComercial.Text, TelefoneValido, "Telefone comercial deve ter DDD + número.");
        ValidarFormatoOpcional(erros, txtEdCelular.Text, TelefoneValido, "Celular deve ter DDD + número.");
        ValidarFormatoOpcional(erros, txtEdPlacaUSADO.Text, ChassiPlacaValido, "Placa do usado deve ter pelo menos 7 letras ou números quando preenchida.");
    }

    private bool ValidarContratoNovo(string modalidadePagamento, string tipo, out string mensagem)
    {
        List<string> erros = new List<string>();
        NormalizarFormatosNovo();
        decimal valorVeiculo = LerMoeda(txtValoVeiculo.Text);
        decimal entrada = LerMoeda(txtEntrada.Text);
        decimal avaliacaoUsado = LerMoeda(txtCarroUsado.Text);
        decimal avaliacaoUtilizada = LerMoeda(txtVlUtilzadoAvaliacao.Text);
        decimal quitacao = LerMoeda(txtQuitacao.Text);
        decimal valorParcela = LerMoeda(txtVlParcelas.Text);
        decimal financiamento = LerMoeda(txtVlFinanciamento.Text);
        decimal saldoAvaliacao = LerMoeda(txtSaldoAvaliacao.Text);

        if (CampoVazio(txtCliente.Text)) erros.Add("Informe o cliente.");
        if (CampoVazio(txtCPFCNPJ.Text)) erros.Add("Informe o CPF/CNPJ.");
        if (CampoVazio(txtMarca.Text)) erros.Add("Informe a marca.");
        if (CampoVazio(txtModelo.Text)) erros.Add("Informe o modelo.");
        if (CampoVazio(txtChassiPlaca.Text)) erros.Add("Informe chassi/placa.");
        else if (!ChassiPlacaValido(txtChassiPlaca.Text)) erros.Add("Chassi/placa deve ter pelo menos 7 letras ou números.");
        if (CampoVazio(tipo)) erros.Add("Selecione se o contrato é novo, usado ou venda direta.");
        if (CampoVazio(modalidadePagamento)) erros.Add("Selecione a modalidade de pagamento: à vista ou financiamento.");
        if (!TextoSelecionadoValido(ddlVendedor.Text)) erros.Add("Selecione o vendedor.");
        if (valorVeiculo <= 0) erros.Add("Valor do veículo deve ser maior que zero. Exemplo: 150000,00.");
        ValidarFormatosNovo(erros);
        ValidarValoresRelacionados(erros, valorVeiculo, entrada, avaliacaoUsado, avaliacaoUtilizada, quitacao);

        if (modalidadePagamento == "F")
        {
            if (CampoVazio(txtFinanceira.Text)) erros.Add("Informe a financeira do financiamento.");
            if (CampoVazio(txtNrParcelas.Text)) erros.Add("Informe a quantidade de parcelas do financiamento.");
            else if (!NumeroParcelasValido(txtNrParcelas.Text)) erros.Add("Quantidade de parcelas deve ser um número entre 1 e 120.");
            if (valorParcela <= 0) erros.Add("Valor da parcela deve ser maior que zero para financiamento.");
        }

        if (financiamento < 0) erros.Add("Financiamento ficou negativo: entrada + avaliação utilizada superam o valor do veículo.");
        if (saldoAvaliacao < 0) erros.Add("Saldo da avaliação ficou negativo: quitação + valor utilizado superam a avaliação do usado.");

        if (erros.Count > 0)
        {
            mensagem = "Revise o contrato antes de gravar:\n- " + String.Join("\n- ", erros.ToArray());
            return false;
        }

        mensagem = "";
        return true;
    }

    private bool ValidarContratoEdicao(string modalidadePagamento, out string mensagem)
    {
        List<string> erros = new List<string>();
        int contrato;
        NormalizarFormatosEdicao();
        decimal valorVeiculo = LerMoeda(txtEdValorVeic.Text);
        decimal entrada = LerMoeda(txtEdEntrada.Text);
        decimal avaliacaoUsado = LerMoeda(txtEdValorUSADO.Text);
        decimal avaliacaoUtilizada = LerMoeda(txtEdVALORUSADOAVAILACAO.Text);
        decimal quitacao = LerMoeda(txtEdQuitacao.Text);
        decimal valorParcela = LerMoeda(txtEdValorParcela.Text);
        decimal financiamento = LerMoeda(txtEdFinanciamento.Text);
        decimal saldoAvaliacao = LerMoeda(txtEdSaldoAvaliacao.Text);

        if (!Int32.TryParse((txtContrato.Text ?? "").Trim(), out contrato) || contrato <= 0) erros.Add("Informe um número de contrato válido para edição.");
        if (CampoVazio(txtEdCliente.Text)) erros.Add("Informe o cliente.");
        if (CampoVazio(txtEdCPF.Text)) erros.Add("Informe o CPF/CNPJ.");
        if (CampoVazio(txtEdMarca.Text)) erros.Add("Informe a marca.");
        if (CampoVazio(txtEdModelo.Text)) erros.Add("Informe o modelo.");
        if (CampoVazio(txtEdChassi.Text)) erros.Add("Informe chassi/placa.");
        else if (!ChassiPlacaValido(txtEdChassi.Text)) erros.Add("Chassi/placa deve ter pelo menos 7 letras ou números.");
        if (CampoVazio(modalidadePagamento)) erros.Add("Selecione a modalidade de pagamento.");
        if (!TextoSelecionadoValido(txtEdVendedor.Text)) erros.Add("Informe o vendedor.");
        if (valorVeiculo <= 0) erros.Add("Valor do veículo deve ser maior que zero. Exemplo: 150000,00.");
        ValidarFormatosEdicao(erros);
        ValidarValoresRelacionados(erros, valorVeiculo, entrada, avaliacaoUsado, avaliacaoUtilizada, quitacao);

        if (modalidadePagamento == "F")
        {
            if (CampoVazio(txtEdFinanceira.Text)) erros.Add("Informe a financeira do financiamento.");
            if (CampoVazio(txtEdNumeroParcelas.Text)) erros.Add("Informe a quantidade de parcelas do financiamento.");
            else if (!NumeroParcelasValido(txtEdNumeroParcelas.Text)) erros.Add("Quantidade de parcelas deve ser um número entre 1 e 120.");
            if (valorParcela <= 0) erros.Add("Valor da parcela deve ser maior que zero para financiamento.");
        }

        if (financiamento < 0) erros.Add("Financiamento ficou negativo: entrada + avaliação utilizada superam o valor do veículo.");
        if (saldoAvaliacao < 0) erros.Add("Saldo da avaliação ficou negativo: quitação + valor utilizado superam a avaliação do usado.");

        if (erros.Count > 0)
        {
            mensagem = "Revise a edição antes de gravar:\n- " + String.Join("\n- ", erros.ToArray());
            return false;
        }

        mensagem = "";
        return true;
    }

    private bool ObterPeriodoConsulta(string inicioTexto, string fimTexto, out DateTime inicio, out DateTime fim)
    {
        bool inicioOk = TentarLerDataBrasil(inicioTexto, out inicio);
        bool fimOk = TentarLerDataBrasil(fimTexto, out fim);

        if (!inicioOk || !fimOk)
        {
            return false;
        }

        if (fim < inicio)
        {
            DateTime troca = inicio;
            inicio = fim;
            fim = troca;
        }

        return true;
    }

    private bool PrepararPeriodoConsulta(TextBox campoInicio, TextBox campoFim, string descricao, out DateTime inicio, out DateTime fim)
    {
        if (!ObterPeriodoConsulta(campoInicio.Text, campoFim.Text, out inicio, out fim))
        {
            ExibirAlerta("Informe uma data inicial e uma data final válidas para consultar contratos " + descricao + ".");
            return false;
        }

        if ((fim.Date - inicio.Date).TotalDays > DiasMaximosConsulta)
        {
            RegistrarContratoOperacao("CONSULTA_PERIODO_EXTENSO", "Filtro=" + descricao + "; Inicio=" + inicio.ToString("dd/MM/yyyy") + "; Fim=" + fim.ToString("dd/MM/yyyy"));
            ExibirAlerta("Para manter a consulta rápida, selecione um período de até 12 meses para contratos " + descricao + ".");
            return false;
        }

        campoInicio.Text = inicio.ToString("dd/MM/yyyy");
        campoFim.Text = fim.ToString("dd/MM/yyyy");
        return true;
    }

    protected void btnAtualizarBI_Click(object sender, EventArgs e)
    {
        InicializarPeriodoBI();
        CarregarBI();
        TabContainerProcesso.ActiveTabIndex = 0;
    }

    private void InicializarPeriodoBI()
    {
        DateTime inicioMes = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        DateTime fimMes = inicioMes.AddMonths(1).AddDays(-1);

        if (txtBiDtInicial.Text.Length == 0)
        {
            txtBiDtInicial.Text = inicioMes.ToString("dd/MM/yyyy");
        }

        if (txtBiDtFinal.Text.Length == 0)
        {
            txtBiDtFinal.Text = fimMes.ToString("dd/MM/yyyy");
        }
    }

    private void CarregarBI()
    {
        DateTime inicio;
        DateTime fim;
        ObterPeriodoBI(out inicio, out fim);

        if ((fim.Date - inicio.Date).Days + 1 > DiasMaximosBI)
        {
            biHtml = "<div class='contract-bi-empty'>Selecione um per&iacute;odo de at&eacute; 32 dias para manter o BI r&aacute;pido e confi&aacute;vel.</div>";
            return;
        }

        try
        {
            List<ContratoBIItem> contratos = BuscarContratosBI(inicio, fim);
            biHtml = MontarHtmlBI(contratos, inicio, fim);
        }
        catch (Exception ex)
        {
            RegistrarContratoOperacao("ERRO_BI", "Inicio=" + inicio.ToString("dd/MM/yyyy") + "; Fim=" + fim.ToString("dd/MM/yyyy") + "; Erro=" + ex.Message);
            biHtml = "<div class='contract-bi-empty'>Não foi possível carregar o BI agora. Tente novamente ou reduza o período pesquisado.</div>";
        }
    }

    private void ObterPeriodoBI(out DateTime inicio, out DateTime fim)
    {
        DateTime inicioPadrao = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        DateTime fimPadrao = inicioPadrao.AddMonths(1).AddDays(-1);

        if (!TentarLerDataBrasil(txtBiDtInicial.Text, out inicio))
        {
            inicio = inicioPadrao;
        }

        if (!TentarLerDataBrasil(txtBiDtFinal.Text, out fim))
        {
            fim = fimPadrao;
        }

        if (fim < inicio)
        {
            DateTime troca = inicio;
            inicio = fim;
            fim = troca;
        }

        txtBiDtInicial.Text = inicio.ToString("dd/MM/yyyy");
        txtBiDtFinal.Text = fim.ToString("dd/MM/yyyy");
    }

    private List<ContratoBIItem> BuscarContratosBI(DateTime inicio, DateTime fim)
    {
        string cacheKey = "contrato-bi:" + MarcaContrato + ":" + CacheVersaoContrato("bi") + ":" + inicio.ToString("yyyyMMdd") + ":" + fim.ToString("yyyyMMdd");
        List<ContratoBIItem> contratosCache = HttpRuntime.Cache[cacheKey] as List<ContratoBIItem>;
        if (contratosCache != null) return contratosCache;

        List<ContratoBIItem> contratos = new List<ContratoBIItem>();
        Veiculos vec = new Veiculos();
        Stopwatch relogioBI = Stopwatch.StartNew();

        try
        {
            vec.Conexao();
            using (SqlCommand oCmd = new SqlCommand())
            {
                oCmd.Connection = vec.oCon;
                oCmd.CommandTimeout = TimeoutConsultaSegundos;
                oCmd.CommandText = @"select id,
                                            isnull(vendedor, '') vendedor,
                                            isnull(tipo, '') tipo,
                                            cast([data] as date) data,
                                            isnull(valorveiculo, 0) valorveiculo,
                                            isnull(modalidade_pagamento, '') modalidade_pagamento
                                     from " + TabelaContratosBI + @"
                                     where [data] >= @inicio
                                       and [data] < dateadd(day, 1, @fim)
                                       and tipo in ('VN', 'VU', 'VD')
                                     order by [data] asc, id asc";
                oCmd.CommandType = CommandType.Text;
                oCmd.Parameters.Add("@inicio", SqlDbType.Date).Value = inicio;
                oCmd.Parameters.Add("@fim", SqlDbType.Date).Value = fim;

                using (SqlDataReader odr = oCmd.ExecuteReader())
                {
                    while (odr.Read())
                    {
                        contratos.Add(new ContratoBIItem
                        {
                            Vendedor = odr["vendedor"].ToString(),
                            Tipo = odr["tipo"].ToString(),
                            Data = Convert.ToDateTime(odr["data"]),
                            Valor = ConverterDecimal(odr["valorveiculo"]),
                            Pagamento = odr["modalidade_pagamento"].ToString()
                        });
                    }
                }
            }
        }
        finally
        {
            vec.FecharConexao();
        }

        if (relogioBI.ElapsedMilliseconds > MilissegundosConsultaLenta)
        {
            RegistrarContratoOperacao("BI_LENTO", "Inicio=" + inicio.ToString("dd/MM/yyyy") + "; Fim=" + fim.ToString("dd/MM/yyyy") + "; Linhas=" + contratos.Count.ToString(CulturaBrasil) + "; Ms=" + relogioBI.ElapsedMilliseconds.ToString(CulturaBrasil));
        }

        HttpRuntime.Cache.Insert(cacheKey, contratos, null, DateTime.Now.AddMinutes(2), System.Web.Caching.Cache.NoSlidingExpiration);
        return contratos;
    }

    private string MontarHtmlBI(List<ContratoBIItem> contratos, DateTime inicio, DateTime fim)
    {
        int total = contratos.Count;
        int totalVN = contratos.Count(x => x.Tipo == "VN");
        int totalVU = contratos.Count(x => x.Tipo == "VU");
        int totalVD = contratos.Count(x => x.Tipo == "VD");
        decimal valorTotal = contratos.Sum(x => x.Valor);
        int diasPeriodo = Math.Max(1, (fim.Date - inicio.Date).Days + 1);
        decimal ticketMedio = total > 0 ? valorTotal / total : 0M;
        decimal mediaDiaria = total > 0 ? Convert.ToDecimal(total) / Convert.ToDecimal(diasPeriodo) : 0M;
        string topVendedor = contratos.GroupBy(x => (x.Vendedor ?? "").Trim().Length == 0 ? "Não informado" : x.Vendedor)
            .OrderByDescending(x => x.Count())
            .ThenBy(x => x.Key)
            .Select(x => x.Key + " (" + x.Count() + ")")
            .FirstOrDefault() ?? "-";

        StringBuilder html = new StringBuilder(12288);
        html.Append("<div class='contract-bi-period'>Período analisado: ");
        html.Append(HttpUtility.HtmlEncode(inicio.ToString("dd/MM/yyyy")));
        html.Append(" a ");
        html.Append(HttpUtility.HtmlEncode(fim.ToString("dd/MM/yyyy")));
        html.Append(" · Atualizado às ");
        html.Append(HttpUtility.HtmlEncode(DateTime.Now.ToString("HH:mm", CulturaBrasil)));
        html.Append("</div>");

        html.Append("<div class='contract-bi-cards'>");
        html.Append(BiCard("Total", total.ToString(), "Contratos no período"));
        html.Append(BiCard("Novos", totalVN.ToString(), "Contratos VN"));
        html.Append(BiCard("Usados", totalVU.ToString(), "Contratos VU"));
        html.Append(BiCard("Venda direta", totalVD.ToString(), "Contratos VD"));
        html.Append(BiCard("Valor total", valorTotal.ToString("C0", CulturaBrasil), "Soma dos veículos"));
        html.Append(BiCard("Ticket médio", ticketMedio.ToString("C0", CulturaBrasil), "Valor médio por contrato"));
        html.Append(BiCard("Média/dia", mediaDiaria.ToString("N1", CulturaBrasil), "Contratos por dia"));
        html.Append(BiCard("Top vendedor", topVendedor, "Maior volume no período"));
        html.Append("</div>");

        if (total == 0)
        {
            html.Append("<div class='contract-bi-empty'>Sem contratos encontrados no período selecionado.</div>");
            return html.ToString();
        }

        Dictionary<string, int> porVendedor = AgruparPorTexto(contratos, "vendedor");
        Dictionary<string, int> porTipo = AgruparPorTexto(contratos, "tipo");
        Dictionary<string, int> porPagamento = AgruparPorTexto(contratos, "pagamento");
        Dictionary<string, decimal> valorPorTipo = AgruparValorPorTexto(contratos, "tipo");
        SortedDictionary<DateTime, int> porDia = AgruparPorDia(contratos, inicio, fim);

        html.Append("<div class='contract-bi-layout'>");
        html.Append("<section class='contract-bi-chart wide'><h3>Evolução diária</h3>");
        html.Append(MontarGraficoDias(porDia));
        html.Append("</section>");
        html.Append("<section class='contract-bi-chart'><h3>Contratos por vendedor</h3>");
        html.Append(MontarBarras(porVendedor, true));
        html.Append("</section>");
        html.Append("<section class='contract-bi-chart'><h3>Tipos de contrato</h3>");
        html.Append(MontarBarras(porTipo, false));
        html.Append("</section>");
        html.Append("<section class='contract-bi-chart'><h3>Forma de pagamento</h3>");
        html.Append(MontarBarras(porPagamento, false));
        html.Append("</section>");
        html.Append("<section class='contract-bi-chart'><h3>Valor por tipo</h3>");
        html.Append(MontarBarrasValor(valorPorTipo));
        html.Append("</section>");
        html.Append("</div>");

        return html.ToString();
    }

    private string BiCard(string label, string value, string caption)
    {
        return "<article><span>" + HttpUtility.HtmlEncode(label) + "</span><strong>"
            + HttpUtility.HtmlEncode(value) + "</strong><small>" + HttpUtility.HtmlEncode(caption) + "</small></article>";
    }

    private Dictionary<string, int> AgruparPorTexto(List<ContratoBIItem> contratos, string campo)
    {
        Dictionary<string, int> grupo = new Dictionary<string, int>();

        foreach (ContratoBIItem contrato in contratos)
        {
            string chave = "";
            if (campo == "vendedor") chave = contrato.Vendedor;
            if (campo == "tipo") chave = NomeTipo(contrato.Tipo);
            if (campo == "pagamento") chave = NomePagamento(contrato.Pagamento);
            if (chave.Trim().Length == 0) chave = "Não informado";

            if (!grupo.ContainsKey(chave)) grupo[chave] = 0;
            grupo[chave]++;
        }

        return grupo;
    }

    private SortedDictionary<DateTime, int> AgruparPorDia(List<ContratoBIItem> contratos, DateTime inicio, DateTime fim)
    {
        SortedDictionary<DateTime, int> grupo = new SortedDictionary<DateTime, int>();
        for (DateTime dia = inicio.Date; dia <= fim.Date; dia = dia.AddDays(1))
        {
            grupo[dia] = 0;
        }

        foreach (ContratoBIItem contrato in contratos)
        {
            DateTime dia = contrato.Data.Date;
            if (!grupo.ContainsKey(dia)) grupo[dia] = 0;
            grupo[dia]++;
        }

        return grupo;
    }

    private Dictionary<string, decimal> AgruparValorPorTexto(List<ContratoBIItem> contratos, string campo)
    {
        Dictionary<string, decimal> grupo = new Dictionary<string, decimal>();

        foreach (ContratoBIItem contrato in contratos)
        {
            string chave = "";
            if (campo == "tipo") chave = NomeTipo(contrato.Tipo);
            if (campo == "vendedor") chave = contrato.Vendedor;
            if (chave.Trim().Length == 0) chave = "Não informado";

            if (!grupo.ContainsKey(chave)) grupo[chave] = 0M;
            grupo[chave] += contrato.Valor;
        }

        return grupo;
    }

    private string MontarBarras(Dictionary<string, int> dados, bool limitar)
    {
        if (dados.Count == 0) return "<p class='contract-bi-muted'>Sem dados para exibir.</p>";
        List<KeyValuePair<string, int>> ordenados = limitar
            ? LimitarRankingComOutros(dados, 12)
            : dados.OrderByDescending(x => x.Value).ThenBy(x => x.Key).ToList();

        int max = ordenados.Max(x => x.Value);
        StringBuilder html = new StringBuilder(4096);
        html.Append("<div class='contract-bi-bars'>");

        foreach (KeyValuePair<string, int> item in ordenados)
        {
            int porcentagem = max == 0 ? 0 : Convert.ToInt32(Math.Round((item.Value * 100.0) / max));
            html.Append("<div class='contract-bi-bar' title='");
            html.Append(HttpUtility.HtmlAttributeEncode(item.Key + " - " + item.Value + " contrato(s)"));
            html.Append("'><div class='contract-bi-bar-head'><span>");
            html.Append(HttpUtility.HtmlEncode(item.Key));
            html.Append("</span><strong>");
            html.Append(item.Value);
            html.Append("</strong></div><div class='contract-bi-track'><span style='width:");
            html.Append(porcentagem);
            html.Append("%'></span></div></div>");
        }

        html.Append("</div>");
        return html.ToString();
    }

    private List<KeyValuePair<string, int>> LimitarRankingComOutros(Dictionary<string, int> dados, int limite)
    {
        List<KeyValuePair<string, int>> ordenados = dados.OrderByDescending(x => x.Value).ThenBy(x => x.Key).ToList();
        if (ordenados.Count <= limite) return ordenados;

        List<KeyValuePair<string, int>> visiveis = ordenados.Take(limite).ToList();
        int outros = ordenados.Skip(limite).Sum(x => x.Value);
        if (outros > 0) visiveis.Add(new KeyValuePair<string, int>("Outros", outros));
        return visiveis;
    }

    private string MontarBarrasValor(Dictionary<string, decimal> dados)
    {
        if (dados.Count == 0) return "<p class='contract-bi-muted'>Sem dados para exibir.</p>";
        List<KeyValuePair<string, decimal>> ordenados = dados.OrderByDescending(x => x.Value).ThenBy(x => x.Key).ToList();

        decimal max = ordenados.Max(x => x.Value);
        StringBuilder html = new StringBuilder(2048);
        html.Append("<div class='contract-bi-bars'>");

        foreach (KeyValuePair<string, decimal> item in ordenados)
        {
            int porcentagem = max == 0 ? 0 : Convert.ToInt32(Math.Round((item.Value * 100M) / max));
            html.Append("<div class='contract-bi-bar'><div class='contract-bi-bar-head'><span>");
            html.Append(HttpUtility.HtmlEncode(item.Key));
            html.Append("</span><strong>");
            html.Append(item.Value.ToString("C0", CulturaBrasil));
            html.Append("</strong></div><div class='contract-bi-track'><span style='width:");
            html.Append(porcentagem);
            html.Append("%'></span></div></div>");
        }

        html.Append("</div>");
        return html.ToString();
    }

    private string MontarGraficoDias(SortedDictionary<DateTime, int> dados)
    {
        if (dados.Count == 0) return "<p class='contract-bi-muted'>Sem dados para exibir.</p>";

        int max = Math.Max(1, dados.Max(x => x.Value));
        const int largura = 720;
        const int altura = 260;
        const double margemEsquerda = 48;
        const double margemDireita = 18;
        const double margemTopo = 18;
        const double margemBaixo = 42;
        double areaLargura = largura - margemEsquerda - margemDireita;
        double areaAltura = altura - margemTopo - margemBaixo;
        int totalPontos = dados.Count;
        int maximoLabels = Math.Min(totalPontos, 7);
        HashSet<int> indicesLabels = new HashSet<int>();
        if (maximoLabels == 1)
        {
            indicesLabels.Add(0);
        }
        else
        {
            for (int i = 0; i < maximoLabels; i++)
            {
                int indiceLabel = Convert.ToInt32(Math.Round(i * (totalPontos - 1.0) / (maximoLabels - 1.0), MidpointRounding.AwayFromZero));
                indicesLabels.Add(indiceLabel);
            }
        }
        int indice = 0;
        double xAnterior = 0;
        double yAnterior = 0;

        StringBuilder caminho = new StringBuilder(2048);
        StringBuilder pontos = new StringBuilder(2048);
        StringBuilder labels = new StringBuilder(2048);
        StringBuilder html = new StringBuilder(8192);

        html.Append("<div class='contract-bi-line-chart'><svg viewBox='0 0 ");
        html.Append(largura.ToString(CultureInfo.InvariantCulture));
        html.Append(" ");
        html.Append(altura.ToString(CultureInfo.InvariantCulture));
        html.Append("' role='img' aria-label='Evolução diária de contratos' preserveAspectRatio='none'>");

        for (int i = 0; i <= 4; i++)
        {
            double yGrade = margemTopo + areaAltura - (areaAltura * i / 4.0);
            int valorGrade = Convert.ToInt32(Math.Round(max * i / 4.0));
            html.Append("<line class='contract-bi-line-grid' x1='");
            html.Append(margemEsquerda.ToString("0.##", CultureInfo.InvariantCulture));
            html.Append("' y1='");
            html.Append(yGrade.ToString("0.##", CultureInfo.InvariantCulture));
            html.Append("' x2='");
            html.Append((largura - margemDireita).ToString("0.##", CultureInfo.InvariantCulture));
            html.Append("' y2='");
            html.Append(yGrade.ToString("0.##", CultureInfo.InvariantCulture));
            html.Append("' />");
            html.Append("<text class='contract-bi-line-y' x='40' y='");
            html.Append((yGrade + 4).ToString("0.##", CultureInfo.InvariantCulture));
            html.Append("'>");
            html.Append(HttpUtility.HtmlEncode(FormatarNumeroEixo(valorGrade)));
            html.Append("</text>");
        }

        foreach (KeyValuePair<DateTime, int> item in dados)
        {
            double x = totalPontos == 1
                ? margemEsquerda + (areaLargura / 2.0)
                : margemEsquerda + (areaLargura * indice / (totalPontos - 1.0));
            double y = margemTopo + areaAltura - (areaAltura * item.Value / max);

            if (indice == 0)
            {
                caminho.Append("M ");
                caminho.Append(x.ToString("0.##", CultureInfo.InvariantCulture));
                caminho.Append(" ");
                caminho.Append(y.ToString("0.##", CultureInfo.InvariantCulture));
            }
            else
            {
                double controleX = (xAnterior + x) / 2.0;
                caminho.Append(" C ");
                caminho.Append(controleX.ToString("0.##", CultureInfo.InvariantCulture));
                caminho.Append(" ");
                caminho.Append(yAnterior.ToString("0.##", CultureInfo.InvariantCulture));
                caminho.Append(", ");
                caminho.Append(controleX.ToString("0.##", CultureInfo.InvariantCulture));
                caminho.Append(" ");
                caminho.Append(y.ToString("0.##", CultureInfo.InvariantCulture));
                caminho.Append(", ");
                caminho.Append(x.ToString("0.##", CultureInfo.InvariantCulture));
                caminho.Append(" ");
                caminho.Append(y.ToString("0.##", CultureInfo.InvariantCulture));
            }

            pontos.Append("<circle class='contract-bi-line-point' cx='");
            pontos.Append(x.ToString("0.##", CultureInfo.InvariantCulture));
            pontos.Append("' cy='");
            pontos.Append(y.ToString("0.##", CultureInfo.InvariantCulture));
            pontos.Append("' r='3.2'><title>");
            pontos.Append(HttpUtility.HtmlEncode(item.Key.ToString("dd/MM/yyyy") + " - " + item.Value + " contrato(s)"));
            pontos.Append("</title></circle>");

            if (indicesLabels.Contains(indice))
            {
                labels.Append("<text class='contract-bi-line-x' x='");
                labels.Append(x.ToString("0.##", CultureInfo.InvariantCulture));
                labels.Append("' y='238'>");
                labels.Append(HttpUtility.HtmlEncode(item.Key.ToString("dd/MM/yyyy")));
                labels.Append("</text>");
            }

            xAnterior = x;
            yAnterior = y;
            indice++;
        }

        html.Append("<path class='contract-bi-line-path' d='");
        html.Append(caminho.ToString());
        html.Append("' />");
        html.Append(pontos.ToString());
        html.Append(labels.ToString());
        html.Append("</svg></div>");
        return html.ToString();
    }

    private string FormatarNumeroEixo(int valor)
    {
        if (valor >= 1000)
        {
            decimal milhar = valor / 1000M;
            return milhar == Decimal.Truncate(milhar)
                ? milhar.ToString("N0", CulturaBrasil) + "k"
                : milhar.ToString("N1", CulturaBrasil) + "k";
        }

        return valor.ToString("N0", CulturaBrasil);
    }

    private string NomeTipo(string tipo)
    {
        if (tipo == "VN") return "Novo";
        if (tipo == "VU") return "Usado";
        if (tipo == "VD") return "Venda direta";
        return "Não informado";
    }

    private string NomePagamento(string pagamento)
    {
        if (pagamento == "A") return "À vista";
        if (pagamento == "F") return "Financiamento";
        return "Não informado";
    }

    private decimal ConverterDecimal(object valor)
    {
        if (valor == null || valor == DBNull.Value) return 0;
        try
        {
            return Convert.ToDecimal(valor);
        }
        catch
        {
            decimal convertido;
            if (decimal.TryParse(valor.ToString(), NumberStyles.Any, CulturaBrasil, out convertido)) return convertido;
            if (decimal.TryParse(valor.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out convertido)) return convertido;
            return 0;
        }
    }

    private List<ContratoLogItem> LerLogsContrato()
    {
        List<ContratoLogItem> logs = new List<ContratoLogItem>();
        try
        {
            string caminho = Server.MapPath("~/App_Data/contrato-operacoes.log");
            if (!File.Exists(caminho)) return logs;

            FileInfo arquivo = new FileInfo(caminho);
            string cacheKey = "contrato-logs:" + MarcaContrato + ":" + arquivo.Length + ":" + arquivo.LastWriteTimeUtc.Ticks;
            List<ContratoLogItem> logsCache = HttpRuntime.Cache[cacheKey] as List<ContratoLogItem>;
            if (logsCache != null) return logsCache;

            string[] linhas = File.ReadAllLines(caminho, Encoding.UTF8);
            int inicio = Math.Max(0, linhas.Length - 1500);
            for (int i = inicio; i < linhas.Length; i++)
            {
                string[] partes = linhas[i].Split('\t');
                if (partes.Length < 5) continue;
                if (!String.Equals(partes[1], MarcaContrato, StringComparison.OrdinalIgnoreCase)) continue;

                DateTime data;
                DateTime.TryParse(partes[0], CulturaBrasil, DateTimeStyles.None, out data);
                logs.Add(new ContratoLogItem
                {
                    Data = data,
                    Usuario = partes[2],
                    Acao = partes[3],
                    Detalhe = partes[4]
                });
            }

            logs = logs.OrderByDescending(x => x.Data).ToList();
            HttpRuntime.Cache.Insert(cacheKey, logs, null, DateTime.Now.AddSeconds(30), System.Web.Caching.Cache.NoSlidingExpiration);
        }
        catch
        {
        }

        return logs;
    }

    private string AuditCard(string label, string value, string caption)
    {
        return "<article><span>" + HttpUtility.HtmlEncode(label) + "</span><strong>"
            + HttpUtility.HtmlEncode(value) + "</strong><small>" + HttpUtility.HtmlEncode(caption) + "</small></article>";
    }

    private bool AcaoComAtencao(string acao)
    {
        acao = (acao ?? "").ToUpperInvariant();
        return acao.StartsWith("ERRO") || acao.StartsWith("VALIDACAO") || acao.StartsWith("CHECKLIST") || acao.IndexOf("DUPLICIDADE") >= 0;
    }

    private string MontarHtmlAuditoriaContrato()
    {
        List<ContratoLogItem> logs = LerLogsContrato();
        if (logs.Count == 0) return "<div class='contract-audit-empty'>Nenhuma ocorrência de contrato registrada para esta marca.</div>";

        DateTime limite = DateTime.Today.AddDays(-30);
        List<ContratoLogItem> recentes = logs.Where(x => x.Data >= limite).ToList();
        if (recentes.Count == 0) recentes = logs.Take(60).ToList();

        int atencoes = recentes.Count(x => AcaoComAtencao(x.Acao));
        int sucessos = recentes.Count(x => x.Acao == "GRAVACAO_SUCESSO" || x.Acao == "EDICAO_SUCESSO");
        int edicoes = recentes.Count(x => x.Acao.StartsWith("EDICAO"));

        StringBuilder html = new StringBuilder(8192);
        html.Append("<div class='contract-audit-meta'>Registros dos últimos 30 dias · Atualizado às ")
            .Append(HttpUtility.HtmlEncode(DateTime.Now.ToString("HH:mm", CulturaBrasil)))
            .Append("</div>");
        html.Append("<div class='contract-audit-cards'>");
        html.Append(AuditCard("Ocorrências", recentes.Count.ToString(), "Últimos registros analisados"));
        html.Append(AuditCard("Atenção", atencoes.ToString(), "Validações, erros e duplicidades"));
        html.Append(AuditCard("Sucessos", sucessos.ToString(), "Gravações e edições concluídas"));
        html.Append(AuditCard("Edições", edicoes.ToString(), "Alterações registradas"));
        html.Append("</div>");

        html.Append("<div class='contract-audit-grid'>");
        html.Append("<section class='contract-audit-box'><h3>Principais ocorrências</h3><div class='contract-audit-bars'>");
        foreach (var grupo in recentes.GroupBy(x => x.Acao).OrderByDescending(x => x.Count()).ThenBy(x => x.Key).Take(8))
        {
            html.Append("<div><span>").Append(HttpUtility.HtmlEncode(grupo.Key)).Append("</span><strong>").Append(grupo.Count()).Append("</strong></div>");
        }
        html.Append("</div></section>");

        html.Append("<section class='contract-audit-box'><h3>Usuários com mais registros</h3><div class='contract-audit-bars'>");
        foreach (var grupo in recentes.GroupBy(x => String.IsNullOrEmpty(x.Usuario) ? "sem usuário" : x.Usuario).OrderByDescending(x => x.Count()).ThenBy(x => x.Key).Take(8))
        {
            html.Append("<div><span>").Append(HttpUtility.HtmlEncode(grupo.Key)).Append("</span><strong>").Append(grupo.Count()).Append("</strong></div>");
        }
        html.Append("</div></section>");

        html.Append("<section class='contract-audit-box'><h3>Últimos registros</h3><div class='contract-audit-list'>");
        foreach (ContratoLogItem item in logs.Take(10))
        {
            html.Append("<article><strong>").Append(HttpUtility.HtmlEncode(item.Acao)).Append("</strong><span>")
                .Append(HttpUtility.HtmlEncode(item.Data == DateTime.MinValue ? "" : item.Data.ToString("dd/MM/yyyy HH:mm")))
                .Append(" · ").Append(HttpUtility.HtmlEncode(item.Usuario)).Append("</span><small>")
                .Append(HttpUtility.HtmlEncode(item.Detalhe)).Append("</small></article>");
        }
        html.Append("</div></section></div>");
        return html.ToString();
    }

    private bool DetalhePossuiContrato(string detalhe, string contrato)
    {
        foreach (string parte in (detalhe ?? "").Split(';'))
        {
            string texto = parte.Trim();
            if (texto.StartsWith("Contrato=", StringComparison.OrdinalIgnoreCase)
                && texto.Substring("Contrato=".Length).Trim() == contrato)
            {
                return true;
            }
        }
        return false;
    }

    private string MontarHistoricoContrato(string contrato)
    {
        contrato = (contrato ?? "").Trim();
        if (contrato.Length == 0) return "<div class='contract-audit-empty'>Informe o ID de um contrato para consultar o histórico.</div>";

        List<ContratoLogItem> logs = LerLogsContrato()
            .Where(x => DetalhePossuiContrato(x.Detalhe, contrato))
            .Take(80)
            .ToList();

        if (logs.Count == 0) return "<div class='contract-audit-empty'>Nenhuma ocorrência encontrada para o contrato " + HttpUtility.HtmlEncode(contrato) + ".</div>";

        StringBuilder html = new StringBuilder(4096);
        html.Append("<section class='contract-audit-history'><h3>Histórico do contrato ")
            .Append(HttpUtility.HtmlEncode(contrato)).Append("</h3>");
        foreach (ContratoLogItem item in logs)
        {
            html.Append("<article><strong>").Append(HttpUtility.HtmlEncode(item.Acao)).Append("</strong><span>")
                .Append(HttpUtility.HtmlEncode(item.Data == DateTime.MinValue ? "" : item.Data.ToString("dd/MM/yyyy HH:mm")))
                .Append(" · ").Append(HttpUtility.HtmlEncode(item.Usuario)).Append("</span><p>")
                .Append(HttpUtility.HtmlEncode(item.Detalhe)).Append("</p></article>");
        }
        html.Append("</section>");
        return html.ToString();
    }

    protected void btnConsultarHistoricoContrato_Click(object sender, EventArgs e)
    {
        auditoriaHtml = MontarHtmlAuditoriaContrato();
        historicoHtml = MontarHistoricoContrato(txtAuditoriaContrato.Text);
    }

    private class ContratoLogItem
    {
        public DateTime Data { get; set; }
        public string Usuario { get; set; }
        public string Acao { get; set; }
        public string Detalhe { get; set; }
    }

    private class ContratoBIItem
    {
        public string Vendedor { get; set; }
        public string Tipo { get; set; }
        public DateTime Data { get; set; }
        public decimal Valor { get; set; }
        public string Pagamento { get; set; }
    }

    protected void rbtnVU_CheckedChanged(object sender, EventArgs e)
    {
        if (rbtnVU.Checked == true)
        {
            lblEmpTrans.Text = "TRANSFERÊNCIA:";
            Panel1.Visible = true;
        }
    }
    protected void rbtnVN_CheckedChanged(object sender, EventArgs e)
    {
        if (rbtnVN.Checked == true)
        {
            lblEmpTrans.Text = "EMPLACAMENTO:";
            Panel1.Visible = true;

        }
    }
    protected void rbtnVD_CheckedChanged(object sender, EventArgs e)
    {
        if (rbtnVD.Checked == true)
        {
            lblEmpTrans.Text = "EMPLACAMENTO:";
            Panel1.Visible = true;

        }
    }
    protected void btnGravar_Click(object sender, EventArgs e)
    {
        if (!CalcularValoresNovo(true))
        {
            RegistrarContratoOperacao("VALIDACAO_CALCULO_NOVO", "Falha ao calcular financiamento/saldo antes da gravação.");
            return;
        }

        if (rBtnModPagFinanciamento.Checked || rBtnModPagVista.Checked)
        {

            string modpag = "";
            string tipo = "";
            if (rBtnModPagVista.Checked)
            {
                modpag = "A";
            }
            if (rBtnModPagFinanciamento.Checked)
            {
                modpag = "F";
            }

            if (rbtnVN.Checked)
            {
                tipo = "VN";
            }
            if (rbtnVU.Checked)
            {
                tipo = "VU";
            }
            if (rbtnVD.Checked)
            {
                tipo = "VD";
            }

            string mensagemValidacao;
            try
            {
                if (!ValidarContratoNovo(modpag, tipo, out mensagemValidacao))
                {
                    RegistrarValidacaoContrato("VALIDACAO_NOVO", DetalheContratoNovo(tipo), mensagemValidacao);
                    ExibirAlerta(mensagemValidacao);
                    return;
                }
            }
            catch (FormatException)
            {
                RegistrarContratoOperacao("VALIDACAO_NOVO_VALOR", DetalheContratoNovo(tipo));
                ExibirAlerta("Revise os campos de valor. Use apenas números no formato 150000,00.");
                return;
            }

            if (!ValidarChecklistFinalNovo(tipo, out mensagemValidacao))
            {
                RegistrarValidacaoContrato("CHECKLIST_NOVO", DetalheContratoNovo(tipo), mensagemValidacao);
                ExibirAlerta(mensagemValidacao);
                return;
            }

            try
            {
                Veiculos vec = new Veiculos();
                string obs;
                string codigo;
                insert_contrato_venda
                (
                    txtCliente.Text, txtEndereco.Text, txtCEP.Text, txtBairro.Text, txtCidade.Text,
                    txtUF.Text, txtCPFCNPJ.Text, txtRGIE.Text, txtNascimento.Text, txtTelREsidencial.Text,
                    txtTelCom.Text, txtCelular.Text, txtEmail.Text, txtMarca.Text, txtModelo.Text, txtCorExterna.Text,
                    txtChassiPlaca.Text, txtAnoMod.Text, txtOpcionais.Text, modpag, txtFinanceira.Text, txtValoVeiculo.Text,
                    txtEmplacamento.Text, txtEntrada.Text, txtFormasPagamento.Text,
                    txtCarroUsado.Text, txtModMarca.Text, txtPlacaVU.Text, txtAnoModelo.Text, txtVlFinanciamento.Text,
                    txtNrParcelas.Text, txtVlParcelas.Text, txtPlano.Text, txtCortesias.Text,
                    txtObs.Text, txtPrevisao.Text, ddlVendedor.Text, tipo, txtVlUtilzadoAvaliacao.Text, txtQuitacao.Text, txtSaldoAvaliacao.Text, out codigo, out obs
                );
                if (String.Equals(obs, "S", StringComparison.OrdinalIgnoreCase))
                {
                    InvalidarCachesContrato();
                    RegistrarContratoOperacao("GRAVACAO_SUCESSO", DetalheContratoNovo(tipo) + "; Contrato=" + codigo);
                    string contratoUrl = HttpUtility.UrlEncode(codigo);
                    if (tipo == "VN")
                    {
                        Response.Redirect("Print-ContratoVN.aspx?contrato=" + contratoUrl);
                    }
                    else if (tipo == "VU")
                    {
                        Response.Redirect("Print-ContratoVU.aspx?contrato=" + contratoUrl);
                    }
                    else if (tipo == "VD")
                    {
                        Response.Redirect("Print-ContratoVD.aspx?contrato=" + contratoUrl);
                    }
                }
                else if (RetornoProcedureDuplicidade(obs, codigo))
                {
                    RegistrarContratoOperacao("DUPLICIDADE_BLOQUEADA_PROCEDURE", "Contrato semelhante=" + codigo + "; CPF/CNPJ=" + MascararDocumentoLog(txtCPFCNPJ.Text) + "; Chassi/Placa=" + txtChassiPlaca.Text + "; Tipo=" + tipo);
                    ExibirAlerta(MensagemDuplicidadeProcedure(codigo));
                }
                else
                {
                    RegistrarContratoOperacao("ERRO_GRAVACAO", "Retorno procedure=" + obs + "; Código=" + codigo);
                    ExibirAlerta(MensagemErroProcedure(obs, codigo));
                }
            }
            catch (Exception ex)
            {
                RegistrarContratoOperacao("ERRO_GRAVACAO", ex.Message);
                ExibirAlerta("Não foi possível gravar o contrato. Revise valores como valor do veículo, entrada, avaliação, quitação e parcelas.");
            }

        }
        else
        {
            RegistrarContratoOperacao("VALIDACAO_NOVO", DetalheContratoNovo("") + "; Pendencias=Modalidade de pagamento nao selecionada");
            ExibirAlerta("Selecione a modalidade de pagamento: à vista ou financiamento.");

        }
    }
    protected void ibtnDadosCliente_Click(object sender, ImageClickEventArgs e)
    {
        try

        {
            Veiculos oVeiculos = new Veiculos();
            string total; string total2;
            oVeiculos.select_financiamento(txtValoVeiculo.Text, txtEntrada.Text, txtVlUtilzadoAvaliacao.Text, txtCarroUsado.Text, txtQuitacao.Text, out total, out total2);
            txtVlFinanciamento.Text = total;
            txtSaldoAvaliacao.Text = total2;
        }
        catch
        {
            ExibirAlerta("Não foi possível calcular. Use valores no formato 150000,00 e confira entrada, avaliação utilizada e quitação.");

        }
    }
    protected void calcula()
    {
        CalcularValoresContrato(true);
    }

    private bool CalcularValoresContrato(bool exibirAlerta)
    {
        bool novo = CalcularValoresNovo(exibirAlerta);
        bool edicao = CalcularValoresEdicao(false);
        return novo && edicao;
    }

    private bool CalcularValoresNovo(bool exibirAlerta)
    {


        try
        {
            NormalizarCampoMoeda(txtValoVeiculo);
            NormalizarCampoMoeda(txtEmplacamento);
            NormalizarCampoMoeda(txtEntrada);
            NormalizarCampoMoeda(txtCarroUsado);
            NormalizarCampoMoeda(txtVlUtilzadoAvaliacao);
            NormalizarCampoMoeda(txtQuitacao);
            NormalizarCampoMoeda(txtSaldoAvaliacao);
            NormalizarCampoMoeda(txtVlFinanciamento);
            NormalizarCampoMoeda(txtVlParcelas);

            decimal financiamento = LerMoeda(txtValoVeiculo.Text) - LerMoeda(txtEntrada.Text) - LerMoeda(txtVlUtilzadoAvaliacao.Text);
            decimal saldoAvaliacao = LerMoeda(txtCarroUsado.Text) - LerMoeda(txtVlUtilzadoAvaliacao.Text) - LerMoeda(txtQuitacao.Text);

            txtVlFinanciamento.Text = FormatarMoedaSistema(financiamento);
            txtSaldoAvaliacao.Text = FormatarMoedaSistema(saldoAvaliacao);
            return true;
        }
        catch (Exception)
        {
            if (exibirAlerta)
            {
                ExibirAlerta("Não consegui calcular os valores. Use números no formato 150000,00 e evite letras nos campos de valor.");
            }
            return false;
        }

    }

    private bool CalcularValoresEdicao(bool exibirAlerta)
    {
        try
        {
            NormalizarCampoMoeda(txtEdValorVeic);
            NormalizarCampoMoeda(txtEdTAXAS);
            NormalizarCampoMoeda(txtEdEntrada);
            NormalizarCampoMoeda(txtEdValorUSADO);
            NormalizarCampoMoeda(txtEdVALORUSADOAVAILACAO);
            NormalizarCampoMoeda(txtEdQuitacao);
            NormalizarCampoMoeda(txtEdSaldoAvaliacao);
            NormalizarCampoMoeda(txtEdFinanciamento);
            NormalizarCampoMoeda(txtEdValorParcela);

            decimal financiamentoEdicao = LerMoeda(txtEdValorVeic.Text) - LerMoeda(txtEdEntrada.Text) - LerMoeda(txtEdVALORUSADOAVAILACAO.Text);
            decimal saldoAvaliacaoEdicao = LerMoeda(txtEdValorUSADO.Text) - LerMoeda(txtEdVALORUSADOAVAILACAO.Text) - LerMoeda(txtEdQuitacao.Text);

            txtEdFinanciamento.Text = FormatarMoedaSistema(financiamentoEdicao);
            txtEdSaldoAvaliacao.Text = FormatarMoedaSistema(saldoAvaliacaoEdicao);
            return true;
        }
        catch (Exception)
        {
            if (exibirAlerta)
            {
                ExibirAlerta("Não consegui calcular os valores. Use números no formato 150000,00 e evite letras nos campos de valor.");
            }
            return false;
        }
    }

    protected void txtCarroUsado_TextChanged(object sender, EventArgs e)
    {
        calcula();
    }
    protected void ImageButton1_Click(object sender, ImageClickEventArgs e)
    {

        ContratoEdicaoCarregado = 0;
        string contratoTexto = (txtContrato.Text ?? "").Trim();
        int contratoId;
        if (!Int32.TryParse(contratoTexto, out contratoId) || contratoId <= 0)
        {
            ExibirAlerta("Informe um número de contrato válido para consultar.");
            txtContrato.Focus();
            return;
        }

        string contrato = contratoId.ToString(CulturaBrasil);
        txtContrato.Text = contrato;

        string cliente; string endereco; string cep; string bairro; string cidade; string UF;
        string cpfcnpj; string RGIE; string nascimento; string tel_residencial; string tel_comercial;
        string tel_celular; string email; string marca; string modelo; string cor_ext; string chassiplaca;
        string anomodelo; string opcinonais; string modalidade_pagamento; string financeira; string valorveiculo;
        string emp_trans; string entrada; string formaspagamento; string carrousado; string modmarcavu;
        string palcavu; string financiamento; string qtdeparcelas; string vlparcelas; string planofinanciamento;
        string cortesias; string obs; string previsaoentrega; string vendedor; string tipo; string data; string multa; string vlutilizadoavaliacao; string vlquitacao; string vlsaldoavaliacao; string anomodeloVU;
        Veiculos vec = new Veiculos();
        try
        {
            vec.select_contrato_venda2(contrato,
            out cliente, out endereco, out cep, out bairro, out cidade
            , out UF, out cpfcnpj, out RGIE, out nascimento, out tel_residencial
            , out tel_comercial, out tel_celular, out email, out marca, out modelo
            , out cor_ext, out chassiplaca, out anomodelo, out opcinonais, out modalidade_pagamento
            , out financeira, out valorveiculo, out emp_trans, out entrada
            , out formaspagamento, out carrousado, out modmarcavu, out palcavu, out anomodeloVU, out financiamento
            , out qtdeparcelas, out vlparcelas, out planofinanciamento, out cortesias
            , out obs, out previsaoentrega, out vendedor, out tipo, out data, out multa, out vlutilizadoavaliacao, out vlquitacao, out vlsaldoavaliacao);
        }
        catch (InvalidOperationException)
        {
            LimparCamposEdicaoContrato();
            RegistrarContratoOperacao("CONTRATO_EDICAO_NAO_ENCONTRADO", "Contrato=" + contrato);
            ExibirAlerta("Contrato " + contrato + " não encontrado. Confira o número digitado e tente novamente.");
            txtContrato.Focus();
            return;
        }
        catch (Exception ex)
        {
            RegistrarContratoOperacao("ERRO_CONSULTA_EDICAO", "Contrato=" + contrato + "; Erro=" + ex.Message);
            ExibirAlerta("Não foi possível consultar o contrato agora. Confira o número e tente novamente.");
            txtContrato.Focus();
            return;
        }

        txtEdCliente.Text = cliente; txtEdEndereco.Text = endereco; txtEdCep.Text = cep; txtEdBairro.Text = bairro; txtEdCidade.Text = cidade; txtEdUF.Text = UF; txtEdCPF.Text = cpfcnpj; txtEdRG.Text = RGIE; txtEdNascimento.Text = nascimento;
        txtEdTelRes.Text = tel_residencial; txtEdComercial.Text = tel_comercial; txtEdCelular.Text = tel_celular; txtEdEmail.Text = email; txtEdMarca.Text = marca; txtEdModelo.Text = modelo; txtEdCorExt.Text = cor_ext; txtEdChassi.Text = chassiplaca;
        txtEdAnomodelo.Text = anomodelo; txtEdOpcionais.Text = opcinonais; txtEdFinanceira.Text = financeira; txtEdValorVeic.Text = valorveiculo; txtEdTAXAS.Text = emp_trans; txtEdEntrada.Text = entrada; txtEdFormasPagamento.Text = formaspagamento;
        txtEdValorUSADO.Text = carrousado; txtEdModMarcaUSADO.Text = modmarcavu; txtEdPlacaUSADO.Text = palcavu; txtEdFinanciamento.Text = financiamento; txtEdNumeroParcelas.Text = qtdeparcelas; txtEdValorParcela.Text = vlparcelas; txtEdPlanoFinanciamento.Text = planofinanciamento;
        txtEdCortesias.Text = cortesias; txtEdObs.Text = obs; txtEdPrevisao.Text = previsaoentrega; txtEdVendedor.Text = vendedor; txtEdVALORUSADOAVAILACAO.Text = vlutilizadoavaliacao; txtEdQuitacao.Text = vlquitacao; txtEdSaldoAvaliacao.Text = vlsaldoavaliacao; txtEdAnoMOdUSADO.Text = anomodeloVU;
        rbtnEdAVISTA.Checked = modalidade_pagamento == "A";
        rbtnEdAprazo.Checked = modalidade_pagamento == "F";
        chkConfereEdicao.Checked = false;
        ContratoEdicaoCarregado = contratoId;
        GuardarSnapshotEdicao();

    }

    protected void btnEditareGravar_Click(object sender, EventArgs e)
    {
        int contratoId = ContratoEdicaoCarregado;
        try
        {
            if (contratoId <= 0)
            {
                RegistrarContratoOperacao("EDICAO_SEM_CONSULTA", "Tentativa de gravar sem contrato carregado.");
                ExibirAlerta("Consulte o contrato novamente antes de gravar as alterações.");
                return;
            }

            txtContrato.Text = contratoId.ToString(CulturaBrasil);
            if (!CalcularValoresEdicao(true))
            {
                RegistrarContratoOperacao("VALIDACAO_CALCULO_EDICAO", "Falha ao calcular financiamento/saldo antes da edição.");
                return;
            }
            string modpag = "";
            if (rbtnEdAVISTA.Checked)
            {
                modpag = "A";
            }
            if (rbtnEdAprazo.Checked)
            {
                modpag = "F";
            }

            string mensagemValidacao;
            try
            {
                if (!ValidarContratoEdicao(modpag, out mensagemValidacao))
                {
                    RegistrarValidacaoContrato("VALIDACAO_EDICAO", DetalheContratoEdicao(), mensagemValidacao);
                    ExibirAlerta(mensagemValidacao);
                    return;
                }
            }
            catch (FormatException)
            {
                RegistrarContratoOperacao("VALIDACAO_EDICAO_VALOR", DetalheContratoEdicao());
                ExibirAlerta("Revise os campos de valor. Use apenas números no formato 150000,00.");
                return;
            }

            if (!chkConfereEdicao.Checked)
            {
                RegistrarContratoOperacao("CHECKLIST_EDICAO", DetalheContratoEdicao() + "; Pendencias=Confirme o checklist da edicao");
                ExibirAlerta("Confirme o checklist da edição antes de gravar.");
                return;
            }


            Veiculos vec = new Veiculos();
            string contrato = vec.update_contrato_venda(contratoId, txtEdCliente.Text, txtEdEndereco.Text, txtEdCep.Text, txtEdBairro.Text, txtEdCidade.Text,
                txtEdUF.Text, txtEdCPF.Text, txtEdRG.Text, txtEdNascimento.Text, txtEdTelRes.Text,
                txtEdComercial.Text, txtEdCelular.Text, txtEdEmail.Text, txtEdMarca.Text, txtEdModelo.Text, txtEdCorExt.Text,
                txtEdChassi.Text, txtEdAnomodelo.Text, txtEdOpcionais.Text, modpag, txtEdFinanceira.Text, Convert.ToString(txtEdValorVeic.Text),
                txtEdTAXAS.Text, txtEdEntrada.Text, txtEdFormasPagamento.Text,
                txtEdValorUSADO.Text, txtEdModMarcaUSADO.Text, txtEdPlacaUSADO.Text, txtEdAnoMOdUSADO.Text, txtEdFinanciamento.Text,
                txtEdNumeroParcelas.Text, txtEdValorParcela.Text, txtEdPlanoFinanciamento.Text, txtEdCortesias.Text,
                txtEdObs.Text, txtEdPrevisao.Text, txtEdVendedor.Text, txtEdVALORUSADOAVAILACAO.Text, txtEdQuitacao.Text, txtEdSaldoAvaliacao.Text);

            RegistrarHistoricoEdicao(contratoId.ToString(CulturaBrasil));
            InvalidarCachesContrato();
            RegistrarContratoOperacao("EDICAO_SUCESSO", DetalheContratoEdicao());
            GuardarSnapshotEdicao();
            chkConfereEdicao.Checked = false;
            ExibirAlerta("Contrato alterado com sucesso.");



        }

        catch (Exception ex)
        {
            RegistrarContratoOperacao("ERRO_EDICAO", "Contrato=" + contratoId.ToString(CulturaBrasil) + "; Erro=" + ex.Message);
            ExibirAlerta("Não foi possível alterar o contrato. Revise valores, modalidade de pagamento, parcelas e vendedor.");
        }

    }

    protected void Button1_Click(object sender, EventArgs e)
    {
        DateTime dtInicio;
        DateTime dtFim;
        if (!PrepararPeriodoConsulta(txtDtInicialVN, txtDtFinalVN, "novos", out dtInicio, out dtFim))
        {
            return;
        }

        string tabelaR;
        try
        {
            select_Tab_ConsultaPeriodo("Print-ContratoVN.aspx", "VN", dtInicio, dtFim, out tabelaR);
        }
        catch (Exception ex)
        {
            RegistrarContratoOperacao("ERRO_CONSULTA", "Tipo=VN; Inicio=" + dtInicio.ToString("dd/MM/yyyy") + "; Fim=" + dtFim.ToString("dd/MM/yyyy") + "; Erro=" + ex.Message);
            tabelaR = ConsultaErroHtml("contratos novos");
        }
        tabela = tabelaR;
    }
    protected void Button2_Click(object sender, EventArgs e)
    {
        DateTime dtInicio;
        DateTime dtFim;
        if (!PrepararPeriodoConsulta(txtDtInicialVU, txtDtFinalVU, "usados", out dtInicio, out dtFim))
        {
            return;
        }

        string tabelaVUR;

        try
        {
            select_Tab_ConsultaPeriodo("Print-ContratoVU.aspx", "VU", dtInicio, dtFim, out tabelaVUR);
        }
        catch (Exception ex)
        {
            RegistrarContratoOperacao("ERRO_CONSULTA", "Tipo=VU; Inicio=" + dtInicio.ToString("dd/MM/yyyy") + "; Fim=" + dtFim.ToString("dd/MM/yyyy") + "; Erro=" + ex.Message);
            tabelaVUR = ConsultaErroHtml("contratos usados");
        }

        tabelaVU = tabelaVUR;
    }
    protected void ButtonVD_Click(object sender, EventArgs e)
    {
        DateTime dtInicio;
        DateTime dtFim;
        if (!PrepararPeriodoConsulta(txtDtInicialVD, txtDtFinalVD, "de venda direta", out dtInicio, out dtFim))
        {
            return;
        }

        string tabelaVDR;
        try
        {
            select_Tab_ConsultaPeriodo("Print-ContratoVD.aspx", "VD", dtInicio, dtFim, out tabelaVDR);
        }
        catch (Exception ex)
        {
            RegistrarContratoOperacao("ERRO_CONSULTA", "Tipo=VD; Inicio=" + dtInicio.ToString("dd/MM/yyyy") + "; Fim=" + dtFim.ToString("dd/MM/yyyy") + "; Erro=" + ex.Message);
            tabelaVDR = ConsultaErroHtml("contratos de venda direta");
        }

        tabelaVD = tabelaVDR;
    }


    private string ConsultaErroHtml(string descricao)
    {
        return "<div class='contract-query-empty'><strong>Não foi possível carregar a consulta.</strong><small>Revise o período e tente novamente. Se continuar, acione a TI informando: "
            + HttpUtility.HtmlEncode(descricao) + ".</small></div>";
    }

    private string ConsultaCell(object valor)
    {
        return "<td style='text-align:center; font-size:12px;'>" + HttpUtility.HtmlEncode(Convert.ToString(valor)) + "</td>";
    }

    private string ConsultaLogCell(string contrato, string tipo)
    {
        string url = "../contrato-auditoria.aspx?marca=" + HttpUtility.UrlEncode(MarcaContrato)
            + "&tipo=" + HttpUtility.UrlEncode(tipo)
            + "&contrato=" + HttpUtility.UrlEncode(contrato);
        return "<td style='text-align:center; font-size:12px;'><a class='contract-log-action' href='"
            + HttpUtility.HtmlAttributeEncode(url)
            + "' target='_blank' rel='noopener'>Log</a></td>";
    }

    private void select_Tab_ConsultaPeriodo(string paginaImpressao, string tipo, DateTime dtInicio, DateTime dtFim, out string tabelaHtml)
    {
        string cacheKey = "contrato-consulta:" + MarcaContrato + ":" + CacheVersaoContrato("consulta") + ":" + tipo + ":" + dtInicio.ToString("yyyyMMdd") + ":" + dtFim.ToString("yyyyMMdd") + ":limite:" + LimiteLinhasConsulta.ToString(CulturaBrasil);
        string tabelaCache = HttpRuntime.Cache[cacheKey] as string;
        if (!String.IsNullOrEmpty(tabelaCache))
        {
            tabelaHtml = tabelaCache;
            return;
        }

        string tableId = tipo == "VN" ? "tblConsultaProcesso" : "tblConsultaProcesso2";
        StringBuilder html = new StringBuilder(32768);
        html.Append("<table cellpadding='0' cellspacing='0' border='0' id='")
            .Append(tableId)
            .Append("' class='display contract-lookup-table' data-contract-type='")
            .Append(HttpUtility.HtmlAttributeEncode(tipo))
            .Append("' data-contract-print='")
            .Append(HttpUtility.HtmlAttributeEncode(paginaImpressao))
            .Append(@"' style='font-family:arial;'>
                        <thead>
                            <tr>
                                <td style='text-align:center; font-size:12px;'>ID</td>
                                <td style='text-align:center; font-size:12px;'>Cliente</td>
                                <td style='text-align:center; font-size:12px;'>CPF/CNPJ</td>
                                <td style='text-align:center; font-size:12px;'>RG</td>
                                <td style='text-align:center; font-size:12px;'>Telefone 1</td>
                                <td style='text-align:center; font-size:12px;'>Telefone 2</td>
                                <td style='text-align:center; font-size:12px;'>Telefone 3</td>
                                <td style='text-align:center; font-size:12px;'>E-mail</td>
                                <td style='text-align:center; font-size:12px;'>Vendedor</td>
                                <td style='text-align:center; font-size:12px;'>Log</td>
                            </tr>
                        </thead><tbody>");

        Veiculos vec = new Veiculos();
        Stopwatch relogioConsulta = Stopwatch.StartNew();
        try
        {
            vec.Conexao();
            using (SqlCommand oCmd = new SqlCommand())
            {
                oCmd.Connection = vec.oCon;
                oCmd.CommandTimeout = TimeoutConsultaSegundos;
                oCmd.CommandText = @"select top (@limiteConsulta) id,
                                            isnull(cliente, '') cliente,
                                            isnull(cpfcnpj, '') cpfcnpj,
                                            isnull(RGIE, '') RGIE,
                                            isnull(tel_residencial, '') tel_residencial,
                                            isnull(tel_comercial, '') tel_comercial,
                                            isnull(tel_celular, '') tel_celular,
                                            isnull(email, '') email,
                                            isnull(vendedor, '') vendedor
                                     from " + TabelaContratosBI + @"
                                     where tipo = @tipo
                                       and [data] >= @dtInicio
                                       and [data] < dateadd(day, 1, @dtFim)
                                     order by [data] desc, id desc";
                oCmd.CommandType = CommandType.Text;
                oCmd.Parameters.Add("@tipo", SqlDbType.VarChar, 2).Value = tipo;
                oCmd.Parameters.Add("@dtInicio", SqlDbType.Date).Value = dtInicio;
                oCmd.Parameters.Add("@dtFim", SqlDbType.Date).Value = dtFim;
                oCmd.Parameters.Add("@limiteConsulta", SqlDbType.Int).Value = LimiteLinhasConsulta + 1;

                int totalLinhas = 0;
                bool limiteExcedido = false;
                using (SqlDataReader odr = oCmd.ExecuteReader(CommandBehavior.SequentialAccess))
                {
                    while (odr.Read())
                    {
                        totalLinhas++;
                        if (totalLinhas > LimiteLinhasConsulta)
                        {
                            limiteExcedido = true;
                            break;
                        }

                        string id = Convert.ToString(odr["id"]);
                        html.Append("<tr>");
                        html.Append("<td style='text-align:center; font-size:12px;'><a href='")
                            .Append(HttpUtility.HtmlAttributeEncode(paginaImpressao))
                            .Append("?contrato=")
                            .Append(HttpUtility.UrlEncode(id))
                            .Append("'>")
                            .Append(HttpUtility.HtmlEncode(id))
                            .Append("</a></td>");
                        html.Append(ConsultaCell(odr["cliente"]));
                        html.Append(ConsultaCell(odr["cpfcnpj"]));
                        html.Append(ConsultaCell(odr["RGIE"]));
                        html.Append(ConsultaCell(odr["tel_residencial"]));
                        html.Append(ConsultaCell(odr["tel_comercial"]));
                        html.Append(ConsultaCell(odr["tel_celular"]));
                        html.Append(ConsultaCell(odr["email"]));
                        html.Append(ConsultaCell(odr["vendedor"]));
                        html.Append(ConsultaLogCell(id, tipo));
                        html.Append("</tr>");
                    }
                }

                if (totalLinhas == 0)
                {
                    html.Append("<tr class='contract-empty-row'><td colspan='10'><strong>Nenhum contrato encontrado neste período.</strong><small>Revise as datas ou tente um período maior.</small></td></tr>");
                }
                else if (limiteExcedido)
                {
                    html.Append("<tr class='contract-limit-row'><td colspan='10'><strong>Mostrando os ")
                        .Append(LimiteLinhasConsulta.ToString(CulturaBrasil))
                        .Append(" contratos mais recentes deste filtro.</strong><small>Para ver resultados mais específicos, reduza o período ou use o filtro da tabela por cliente, CPF/CNPJ ou vendedor.</small></td></tr>");
                    RegistrarContratoOperacao("CONSULTA_LIMITE_RESULTADO", "Tipo=" + tipo + "; Inicio=" + dtInicio.ToString("dd/MM/yyyy") + "; Fim=" + dtFim.ToString("dd/MM/yyyy") + "; Limite=" + LimiteLinhasConsulta.ToString(CulturaBrasil));
                }

                if (relogioConsulta.ElapsedMilliseconds > MilissegundosConsultaLenta)
                {
                    RegistrarContratoOperacao("CONSULTA_LENTA", "Tipo=" + tipo + "; Inicio=" + dtInicio.ToString("dd/MM/yyyy") + "; Fim=" + dtFim.ToString("dd/MM/yyyy") + "; Linhas=" + totalLinhas.ToString(CulturaBrasil) + "; LimiteExcedido=" + limiteExcedido.ToString() + "; Ms=" + relogioConsulta.ElapsedMilliseconds.ToString(CulturaBrasil));
                }
            }
        }
        finally
        {
            vec.FecharConexao();
        }

        html.Append("</tbody></table>");
        tabelaHtml = html.ToString();
        HttpRuntime.Cache.Insert(cacheKey, tabelaHtml, null, DateTime.Now.AddSeconds(45), System.Web.Caching.Cache.NoSlidingExpiration);
    }






    public void insert_contrato_venda
        (
              string cliente
            , string endereco
            , string cep
            , string bairro
            , string cidade
            , string UF
            , string cpfcnpj
            , string RGIE
            , string nascimento
            , string tel_residencial
            , string tel_comercial
            , string tel_celular
            , string email
            , string marca
            , string modelo
            , string cor_ext
            , string chassiplaca
            , string anomodelo
            , string opcinonais
            , string modalidade_pagamento
            , string financeira
            , string valorveiculo
            , string emp_trans
            , string entrada
            , string formaspagamento
            , string carrousado
            , string modmarcavu
            , string palcavu
            , string anomodeloVU
            , string financiamento
            , string qtdeparcelas
            , string vlparcelas
            , string planofinanciamento
            , string cortesias
            , string obs
            , string previsaoentrega
            , string vendedor
            , string tipo
            , string vlutilizadoavaliacao
            , string vlquitacao
            , string vlsaldoavaliacao
            , out string codigoResponse
            , out string obsResponse
        )
    {
        codigoResponse = "";
        obsResponse = "N";

        Veiculos vec = new Veiculos();
        if (valorveiculo == "") { valorveiculo = "0"; }
        if (emp_trans == "") { emp_trans = "0"; }
        if (entrada == "") { entrada = "0"; }
        if (carrousado == "") { carrousado = "0"; }
        if (financiamento == "") { financiamento = "0"; }
        if (vlparcelas == "") { vlparcelas = "0"; }
        try
        {
            vec.Conexao();

            SqlCommand oCmd = new SqlCommand();
            oCmd.Connection = vec.oCon;
            oCmd.CommandText = "APP..veiculos_insert_contrato_venda";
            oCmd.CommandType = CommandType.StoredProcedure;
            oCmd.Parameters.Add("@cliente", SqlDbType.VarChar).Value = cliente;
            oCmd.Parameters.Add("@endereco", SqlDbType.VarChar).Value = endereco;
            oCmd.Parameters.Add("@cep", SqlDbType.VarChar).Value = cep;
            oCmd.Parameters.Add("@bairro", SqlDbType.VarChar).Value = bairro;
            oCmd.Parameters.Add("@cidade", SqlDbType.VarChar).Value = cidade;
            oCmd.Parameters.Add("@UF", SqlDbType.VarChar).Value = UF;
            oCmd.Parameters.Add("@cpfcnpj", SqlDbType.VarChar).Value = cpfcnpj;
            oCmd.Parameters.Add("@RGIE", SqlDbType.VarChar).Value = RGIE;
            oCmd.Parameters.Add("@nascimento", SqlDbType.VarChar).Value = nascimento;
            oCmd.Parameters.Add("@tel_residencial", SqlDbType.VarChar).Value = tel_residencial;
            oCmd.Parameters.Add("@tel_comercial", SqlDbType.VarChar).Value = tel_comercial;
            oCmd.Parameters.Add("@tel_celular", SqlDbType.VarChar).Value = tel_celular;
            oCmd.Parameters.Add("@email", SqlDbType.VarChar).Value = email;
            oCmd.Parameters.Add("@marca", SqlDbType.VarChar).Value = marca;
            oCmd.Parameters.Add("@modelo", SqlDbType.VarChar).Value = modelo;
            oCmd.Parameters.Add("@cor_ext", SqlDbType.VarChar).Value = cor_ext;
            oCmd.Parameters.Add("@chassiplaca", SqlDbType.VarChar).Value = chassiplaca;
            oCmd.Parameters.Add("@anomodelo", SqlDbType.VarChar).Value = anomodelo;
            oCmd.Parameters.Add("@opcinonais", SqlDbType.VarChar).Value = opcinonais;
            oCmd.Parameters.Add("@modalidade_pagamento", SqlDbType.VarChar).Value = modalidade_pagamento;
            oCmd.Parameters.Add("@financeira", SqlDbType.VarChar).Value = financeira;
            oCmd.Parameters.Add("@valorveiculo", SqlDbType.Float).Value = Convert.ToDouble(valorveiculo);
            oCmd.Parameters.Add("@emp_trans", SqlDbType.Float).Value = Convert.ToDouble(emp_trans);
            oCmd.Parameters.Add("@entrada", SqlDbType.Float).Value = Convert.ToDouble(entrada);
            oCmd.Parameters.Add("@formaspagamento", SqlDbType.VarChar).Value = formaspagamento;
            oCmd.Parameters.Add("@carrousado", SqlDbType.Float).Value = Convert.ToDouble(carrousado);
            oCmd.Parameters.Add("@modmarcavu", SqlDbType.VarChar).Value = modmarcavu;
            oCmd.Parameters.Add("@palcavu", SqlDbType.VarChar).Value = palcavu;
            oCmd.Parameters.Add("@anomodeloVU", SqlDbType.VarChar).Value = anomodeloVU;
            oCmd.Parameters.Add("@financiamento", SqlDbType.Float).Value = Convert.ToDouble(financiamento);
            oCmd.Parameters.Add("@qtdeparcelas", SqlDbType.VarChar).Value = qtdeparcelas;
            oCmd.Parameters.Add("@vlparcelas", SqlDbType.Float).Value = Convert.ToDouble(vlparcelas);
            oCmd.Parameters.Add("@planofinanciamento", SqlDbType.VarChar).Value = planofinanciamento;
            oCmd.Parameters.Add("@cortesias", SqlDbType.VarChar).Value = cortesias;
            oCmd.Parameters.Add("@obs", SqlDbType.VarChar).Value = obs;
            oCmd.Parameters.Add("@previsaoentrega", SqlDbType.VarChar).Value = previsaoentrega;
            oCmd.Parameters.Add("@vendedor", SqlDbType.VarChar).Value = vendedor;
            oCmd.Parameters.Add("@tipo", SqlDbType.VarChar).Value = tipo;
            oCmd.Parameters.Add("@vlutilizadoavaliacao", SqlDbType.Float).Value = Convert.ToDouble(vlutilizadoavaliacao);
            oCmd.Parameters.Add("@vlquitacao", SqlDbType.Float).Value = Convert.ToDouble(vlquitacao);
            oCmd.Parameters.Add("@vlsaldoavaliacao", SqlDbType.Float).Value = Convert.ToDouble(vlsaldoavaliacao);

            SqlDataReader odr = oCmd.ExecuteReader();
            odr.Read();
            codigoResponse = odr["id"].ToString();
            obsResponse = odr["obs"].ToString();
        }
        catch
        {
            obsResponse = "E";
        }
        finally
        {
            vec.FecharConexao();
        }
    }
}
