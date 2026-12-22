using System.Collections.Generic;
using System.Linq;
using static UniBlocks.ArgSpec;

namespace UniBlocks
{
    /// <summary>
    /// Every built-in block, grouped by category. Each block's <see cref="BlockDef.Code"/> template is used both
    /// to write C# and to recognise C# when a script is read back into blocks.
    /// Order matters for reading: more specific templates come before general ones.
    /// </summary>
    public static class UnityBlocks
    {
        public static readonly List<Category> Categories = new List<Category>();
        public static readonly List<BlockDef> All = new List<BlockDef>();
        static readonly Dictionary<string, BlockDef> byId = new Dictionary<string, BlockDef>();

        public static Category Events, Flow, Move, Physics, Input, Objects, Judge, Calc, Vars, Funcs, CodeCat, Advanced;

        public static BlockDef Get(string id) => byId.TryGetValue(id, out var d) ? d : FunctionDefs.Get(id);
        public static IEnumerable<BlockDef> In(Category c) => All.Where(d => d.Cat == c);

        public static BlockDef RawStatement, RawExpression, RawMember, VarGet, StopFunction, NameValue, CallStatement;

        static UnityBlocks()
        {
            Events = Cat("events", "이벤트", "#00B400");
            Flow = Cat("flow", "흐름", "#19BAEA");
            Move = Cat("move", "움직임", "#AD3EFB");
            Physics = Cat("physics", "물리", "#FF6E4A");
            Input = Cat("input", "입력", "#2D9CDB");
            Objects = Cat("objects", "오브젝트", "#FF3A61");
            Judge = Cat("judge", "판단", "#4562F5");
            Calc = Cat("calc", "계산", "#E8A70C");
            Vars = Cat("vars", "변수", "#DD47D8");
            Funcs = Cat("funcs", "함수", "#DE5C04");
            CodeCat = Cat("code", "코드", "#0E9F9A");
            Advanced = Cat("advanced", "C# 직접", "#6B7280");

            DefineEvents();
            DefineFlow();
            DefineMove();
            DefinePhysics();
            DefineInput();
            DefineObjects();
            DefineJudge();
            DefineCalc();
            DefineVars();
            DefineCode();
            DefineAdvanced();
        }

        static Category Cat(string id, string name, string hex)
        {
            var c = new Category(id, name, hex);
            Categories.Add(c);
            return c;
        }

        static BlockDef Add(BlockDef d) { All.Add(d); byId[d.Id] = d; return d; }

        static BlockDef Hat(string id, string label, string method, string paramType = null, params ArgSpec[] a) =>
            Add(new BlockDef { Id = id, Cat = Events, Shape = BlockShape.Hat, Template = label, HatMethod = method, HatParamType = paramType, Args = a });

        static BlockDef Cmd(string id, Category c, string label, string code, params ArgSpec[] a) =>
            Add(new BlockDef { Id = id, Cat = c, Shape = BlockShape.Command, Template = label, Code = code, Args = a });

        static BlockDef C(string id, Category c, string label, string code, params ArgSpec[] a) =>
            Add(new BlockDef { Id = id, Cat = c, Shape = BlockShape.CBlock, Template = label, Code = code, Args = a });

        static BlockDef Rep(string id, Category c, string label, string type, string code, params ArgSpec[] a) =>
            Add(new BlockDef { Id = id, Cat = c, Shape = BlockShape.Reporter, Template = label, OutputType = type, Code = code, Args = a });

        static BlockDef Pred(string id, Category c, string label, string code, params ArgSpec[] a) =>
            Add(new BlockDef { Id = id, Cat = c, Shape = BlockShape.Boolean, Template = label, OutputType = CType.Bool, Code = code, Args = a });

        // ------------------------------------------------------------------ option lists

        public static readonly ArgSpec KeyArg = BuildKeyArg();

        static ArgSpec BuildKeyArg()
        {
            var l = new List<(string, string)>
            {
                ("스페이스", "KeyCode.Space"), ("엔터", "KeyCode.Return"), ("위쪽 화살표", "KeyCode.UpArrow"),
                ("아래쪽 화살표", "KeyCode.DownArrow"), ("왼쪽 화살표", "KeyCode.LeftArrow"), ("오른쪽 화살표", "KeyCode.RightArrow"),
                ("왼쪽 Shift", "KeyCode.LeftShift"), ("왼쪽 Ctrl", "KeyCode.LeftControl"), ("Esc", "KeyCode.Escape")
            };
            for (char ch = 'A'; ch <= 'Z'; ch++) l.Add((ch.ToString(), "KeyCode." + ch));
            for (char ch = '0'; ch <= '9'; ch++) l.Add((ch.ToString(), "KeyCode.Alpha" + ch));
            return Drop(CType.KeyCode, l.ToArray());
        }

        static ArgSpec AnyNum(string def) => new ArgSpec { Kind = ArgKind.Number, Type = CType.Any, Default = def };

        static ArgSpec BoolDrop(string onLabel, string offLabel) => Drop(CType.Bool, (onLabel, "true"), (offLabel, "false"));

        static ArgSpec ColorArg() => Drop(CType.Color,
            ("빨강", "Color.red"), ("초록", "Color.green"), ("파랑", "Color.blue"), ("노랑", "Color.yellow"),
            ("하양", "Color.white"), ("검정", "Color.black"), ("회색", "Color.gray"), ("청록", "Color.cyan"),
            ("자홍", "Color.magenta"), ("투명", "Color.clear"));

        static ArgSpec MouseButton() => Drop(CType.Int, ("왼쪽", "0"), ("오른쪽", "1"), ("가운데", "2"));

        public static List<Opt> FieldOptions(BlockDocument d) => d.Fields.Select(f => new Opt(f.Name, f.Name)).ToList();

        static ArgSpec FieldsOfType(params string[] types) => Dyn(types[0], d =>
            d.Fields.Where(f => types.Contains(f.Type)).Select(f => new Opt(f.Name, f.Name)).ToList());

        // ------------------------------------------------------------------ 이벤트

        static void DefineEvents()
        {
            Hat("ev_start", "시작할 때 (Start)", "Start");
            Hat("ev_update", "매 프레임마다 (Update)", "Update");
            Hat("ev_fixed", "물리 계산마다 (FixedUpdate)", "FixedUpdate");
            Hat("ev_late", "프레임 끝마다 (LateUpdate)", "LateUpdate");
            Hat("ev_awake", "처음 만들어질 때 (Awake)", "Awake");
            Hat("ev_enable", "켜질 때 (OnEnable)", "OnEnable");
            Hat("ev_disable", "꺼질 때 (OnDisable)", "OnDisable");
            Hat("ev_destroy", "없어질 때 (OnDestroy)", "OnDestroy");
            var key = Hat("ev_key", "%1 키를 눌렀을 때", "Update", null, KeyArg);
            key.HatWrap = "if (Input.GetKeyDown(_0_))";
            key.Importable = false;
            Hat("ev_mouse_down", "이 오브젝트를 클릭했을 때 (OnMouseDown)", "OnMouseDown");
            Hat("ev_mouse_up", "클릭을 뗐을 때 (OnMouseUp)", "OnMouseUp");
            Hat("ev_col_enter", "무언가와 부딪혔을 때 (OnCollisionEnter)", "OnCollisionEnter", "Collision");
            Hat("ev_col_exit", "부딪힌 것에서 떨어졌을 때 (OnCollisionExit)", "OnCollisionExit", "Collision");
            Hat("ev_trig_enter", "트리거에 들어왔을 때 (OnTriggerEnter)", "OnTriggerEnter", "Collider");
            Hat("ev_trig_exit", "트리거에서 나갔을 때 (OnTriggerExit)", "OnTriggerExit", "Collider");
            Hat("ev_col_enter2d", "무언가와 부딪혔을 때 (2D)", "OnCollisionEnter2D", "Collision2D");
            Hat("ev_col_exit2d", "부딪힌 것에서 떨어졌을 때 (2D)", "OnCollisionExit2D", "Collision2D");
            Hat("ev_trig_enter2d", "트리거에 들어왔을 때 (2D)", "OnTriggerEnter2D", "Collider2D");
            Hat("ev_trig_exit2d", "트리거에서 나갔을 때 (2D)", "OnTriggerExit2D", "Collider2D");
        }

        // ------------------------------------------------------------------ 흐름

        static void DefineFlow()
        {
            Cmd("wait_seconds", Flow, "%1 초 기다리기", "yield return new WaitForSeconds(_0_);", Num(1)).Yields = true;
            Cmd("wait_frame", Flow, "다음 프레임까지 기다리기", "yield return null;").Yields = true;
            Cmd("wait_until", Flow, "%1 이(가) 될 때까지 기다리기", "yield return new WaitUntil(() => _0_);", Bool()).Yields = true;
            C("repeat", Flow, "%1 번 반복하기", "for (int _L_ = 0; _L_ < _0_; _L_++)\n{\n_S0_;\n}", Int(10));
            var forever = C("forever", Flow, "계속 반복하기 (매 프레임)", "while (true)\n{\n_S0_;\nyield return null;\n}");
            forever.Yields = true;
            forever.Terminal = true;
            C("repeat_while", Flow, "%1 인 동안 반복하기", "while (_0_)\n{\n_S0_;\n}", Bool());
            C("if", Flow, "만일 %1 (이)라면", "if (_0_)\n{\n_S0_;\n}", Bool());
            Add(new BlockDef
            {
                Id = "if_else", Cat = Flow, Shape = BlockShape.CElse, Template = "만일 %1 (이)라면", ElseLabel = "아니면",
                Code = "if (_0_)\n{\n_S0_;\n}\nelse\n{\n_S1_;\n}", Args = new[] { Bool() }
            });
            Cmd("break", Flow, "반복 중단하기", "break;");
            Cmd("continue", Flow, "다음 반복으로 건너뛰기", "continue;");
            StopFunction = Cmd("stop_function", Flow, "여기서 끝내기 (return)", "return;");
            StopFunction.Terminal = true;
            Cmd("invoke", Flow, "%1 함수를 %2 초 뒤에 실행하기", "Invoke(_0_, _1_);", Txt("MyFunction"), Num(1));
        }

        // ------------------------------------------------------------------ 움직임

        static void DefineMove()
        {
            Cmd("move_forward_dt", Move, "앞으로 초당 %1 만큼 움직이기", "transform.Translate(Vector3.forward * _0_ * Time.deltaTime);", Num(5));
            Cmd("move_dir_dt", Move, "x %1 y %2 z %3 방향으로 초당 %4 만큼 움직이기",
                "transform.Translate(new Vector3(_0_, _1_, _2_) * _3_ * Time.deltaTime);", Num(1), Num(0), Num(0), Num(5));
            Cmd("translate", Move, "x: %1 y: %2 z: %3 만큼 움직이기", "transform.Translate(_0_, _1_, _2_);", Num(1), Num(0), Num(0));
            Cmd("set_pos", Move, "x: %1 y: %2 z: %3 위치로 이동하기", "transform.position = new Vector3(_0_, _1_, _2_);", Num(0), Num(0), Num(0));
            Cmd("set_x", Move, "x 좌표를 %1 (으)로 정하기", "transform.position = new Vector3(_0_, transform.position.y, transform.position.z);", Num(0));
            Cmd("set_y", Move, "y 좌표를 %1 (으)로 정하기", "transform.position = new Vector3(transform.position.x, _0_, transform.position.z);", Num(0));
            Cmd("set_z", Move, "z 좌표를 %1 (으)로 정하기", "transform.position = new Vector3(transform.position.x, transform.position.y, _0_);", Num(0));
            Cmd("set_pos_vec", Move, "%1 위치로 이동하기", "transform.position = _0_;", Code("Vector3.zero", CType.Vector3));
            Cmd("change_x", Move, "x 좌표를 %1 만큼 바꾸기", "transform.position += new Vector3(_0_, 0f, 0f);", Num(1));
            Cmd("change_y", Move, "y 좌표를 %1 만큼 바꾸기", "transform.position += new Vector3(0f, _0_, 0f);", Num(1));
            Cmd("change_z", Move, "z 좌표를 %1 만큼 바꾸기", "transform.position += new Vector3(0f, 0f, _0_);", Num(1));
            Cmd("move_towards", Move, "%1 쪽으로 초당 %2 만큼 다가가기",
                "transform.position = Vector3.MoveTowards(transform.position, _0_, _1_ * Time.deltaTime);", Code("Vector3.zero", CType.Vector3), Num(3));
            Cmd("rotate_dt", Move, "y축으로 초당 %1 도 회전하기", "transform.Rotate(0f, _0_ * Time.deltaTime, 0f);", Num(90));
            Cmd("rotate_z_dt", Move, "z축으로 초당 %1 도 회전하기 (2D)", "transform.Rotate(0f, 0f, _0_ * Time.deltaTime);", Num(90));
            Cmd("rotate", Move, "x: %1 y: %2 z: %3 도 회전하기", "transform.Rotate(_0_, _1_, _2_);", Num(0), Num(15), Num(0));
            Cmd("set_rot", Move, "방향을 x: %1 y: %2 z: %3 (으)로 정하기", "transform.rotation = Quaternion.Euler(_0_, _1_, _2_);", Num(0), Num(0), Num(0));
            Cmd("look_at", Move, "%1 쪽 바라보기", "transform.LookAt(_0_);", Code("Vector3.zero", CType.Vector3));
            Cmd("set_scale", Move, "크기를 x: %1 y: %2 z: %3 (으)로 정하기", "transform.localScale = new Vector3(_0_, _1_, _2_);", Num(1), Num(1), Num(1));

            Rep("pos_x", Move, "x 좌표", CType.Float, "transform.position.x");
            Rep("pos_y", Move, "y 좌표", CType.Float, "transform.position.y");
            Rep("pos_z", Move, "z 좌표", CType.Float, "transform.position.z");
            Rep("position", Move, "위치", CType.Vector3, "transform.position");
            Rep("forward", Move, "앞쪽 방향", CType.Vector3, "transform.forward");
            Rep("vec3", Move, "x: %1 y: %2 z: %3 벡터", CType.Vector3, "new Vector3(_0_, _1_, _2_)", Num(0), Num(0), Num(0));
            Rep("vec2", Move, "x: %1 y: %2 벡터 (2D)", CType.Vector2, "new Vector2(_0_, _1_)", Num(0), Num(0));
            Rep("distance", Move, "%1 와(과) %2 사이의 거리", CType.Float, "Vector3.Distance(_0_, _1_)",
                Code("transform.position", CType.Vector3), Code("Vector3.zero", CType.Vector3));
            Rep("vec_const", Move, "%1 벡터", CType.Vector3, "_0_", Drop(CType.Vector3,
                ("0", "Vector3.zero"), ("위", "Vector3.up"), ("아래", "Vector3.down"), ("왼쪽", "Vector3.left"),
                ("오른쪽", "Vector3.right"), ("앞", "Vector3.forward"), ("뒤", "Vector3.back"), ("1", "Vector3.one")));
        }

        // ------------------------------------------------------------------ 물리

        static void DefinePhysics()
        {
            Cmd("add_force", Physics, "x: %1 y: %2 z: %3 힘 주기", "GetComponent<Rigidbody>().AddForce(_0_, _1_, _2_);", Num(0), Num(10), Num(0));
            Cmd("jump", Physics, "위쪽으로 %1 만큼 튀어오르기", "GetComponent<Rigidbody>().AddForce(Vector3.up * _0_, ForceMode.Impulse);", Num(5));
            Cmd("set_velocity", Physics, "속도를 x: %1 y: %2 z: %3 (으)로 정하기",
                "GetComponent<Rigidbody>().velocity = new Vector3(_0_, _1_, _2_);", Num(0), Num(0), Num(0));
            Cmd("add_force2d", Physics, "x: %1 y: %2 힘 주기 (2D)", "GetComponent<Rigidbody2D>().AddForce(new Vector2(_0_, _1_));", Num(0), Num(10));
            Cmd("jump2d", Physics, "위쪽으로 %1 만큼 튀어오르기 (2D)", "GetComponent<Rigidbody2D>().AddForce(Vector2.up * _0_, ForceMode2D.Impulse);", Num(5));
            Cmd("set_velocity2d", Physics, "속도를 x: %1 y: %2 (으)로 정하기 (2D)", "GetComponent<Rigidbody2D>().velocity = new Vector2(_0_, _1_);", Num(0), Num(0));
            Cmd("set_velocity2d_x", Physics, "x 속도를 %1 (으)로 정하기 (2D)",
                "GetComponent<Rigidbody2D>().velocity = new Vector2(_0_, GetComponent<Rigidbody2D>().velocity.y);", Num(5));
            Rep("velocity", Physics, "속도", CType.Vector3, "GetComponent<Rigidbody>().velocity");
            Rep("velocity2d", Physics, "속도 (2D)", CType.Vector2, "GetComponent<Rigidbody2D>().velocity");
            Rep("hit_object", Physics, "부딪힌 오브젝트", CType.GameObject, "_P_.gameObject");
            Pred("hit_tag", Physics, "부딪힌 오브젝트의 태그가 %1 인가?", "_P_.gameObject.CompareTag(_0_)", Txt("Player"));
        }

        // ------------------------------------------------------------------ 입력

        static void DefineInput()
        {
            Pred("key_held", Input, "%1 키를 누르고 있는가?", "Input.GetKey(_0_)", KeyArg);
            Pred("key_down", Input, "%1 키를 막 눌렀는가?", "Input.GetKeyDown(_0_)", KeyArg);
            Pred("key_up", Input, "%1 키를 막 뗐는가?", "Input.GetKeyUp(_0_)", KeyArg);
            Pred("mouse_held", Input, "마우스 %1 버튼을 누르고 있는가?", "Input.GetMouseButton(_0_)", MouseButton());
            Pred("mouse_down", Input, "마우스 %1 버튼을 막 눌렀는가?", "Input.GetMouseButtonDown(_0_)", MouseButton());
            var axes = Drop(CType.String, ("가로 (Horizontal)", "\"Horizontal\""), ("세로 (Vertical)", "\"Vertical\""),
                ("마우스 X", "\"Mouse X\""), ("마우스 Y", "\"Mouse Y\""), ("점프 (Jump)", "\"Jump\""));
            Rep("axis", Input, "%1 축 값", CType.Float, "Input.GetAxis(_0_)", axes);
            Rep("axis_raw", Input, "%1 축 값 (즉시)", CType.Float, "Input.GetAxisRaw(_0_)", axes);
            Rep("mouse_pos", Input, "마우스 위치 (화면)", CType.Vector3, "Input.mousePosition");
        }

        // ------------------------------------------------------------------ 오브젝트

        static void DefineObjects()
        {
            Cmd("log", Objects, "%1 출력하기 (Debug.Log)", "Debug.Log(_0_);", new ArgSpec { Kind = ArgKind.Text, Type = CType.Any, Default = "안녕!" });
            Cmd("instantiate", Objects, "%1 을(를) %2 위치에 만들기", "Instantiate(_0_, _1_, Quaternion.identity);",
                FieldsOfType(CType.GameObject, CType.Transform), Code("transform.position", CType.Vector3));
            Cmd("destroy_self", Objects, "이 오브젝트 없애기", "Destroy(gameObject);");
            Cmd("destroy_self_after", Objects, "%1 초 뒤에 이 오브젝트 없애기", "Destroy(gameObject, _0_);", Num(2));
            Cmd("destroy", Objects, "%1 없애기", "Destroy(_0_);", Code("gameObject", CType.GameObject));
            Cmd("set_active", Objects, "%1 을(를) %2", "_0_.SetActive(_1_);", Code("gameObject", CType.GameObject), BoolDrop("켜기", "끄기"));
            Cmd("set_color", Objects, "색깔을 %1 (으)로 정하기", "GetComponent<Renderer>().material.color = _0_;", ColorArg());
            Cmd("set_sprite_color", Objects, "스프라이트 색깔을 %1 (으)로 정하기", "GetComponent<SpriteRenderer>().color = _0_;", ColorArg());
            Cmd("flip_x", Objects, "스프라이트 좌우 뒤집기 %1", "GetComponent<SpriteRenderer>().flipX = _0_;", BoolDrop("켜기", "끄기"));
            Cmd("anim_trigger", Objects, "애니메이션 트리거 %1 실행하기", "GetComponent<Animator>().SetTrigger(_0_);", Txt("Jump"));
            Cmd("anim_bool", Objects, "애니메이션 %1 값을 %2 (으)로 정하기", "GetComponent<Animator>().SetBool(_0_, _1_);", Txt("Run"), BoolDrop("참", "거짓"));
            Cmd("play_sound", Objects, "소리 재생하기 (AudioSource)", "GetComponent<AudioSource>().Play();");
            Cmd("load_scene", Objects, "%1 장면 불러오기", "UnityEngine.SceneManagement.SceneManager.LoadScene(_0_);", Txt("SampleScene"));

            Rep("this_object", Objects, "이 오브젝트", CType.GameObject, "gameObject");
            Rep("find", Objects, "%1 이름의 오브젝트", CType.GameObject, "GameObject.Find(_0_)", Txt("Player"));
            Rep("object_name", Objects, "%1 의 이름", CType.String, "_0_.name", Code("gameObject", CType.GameObject));
            Pred("compare_tag", Objects, "%1 의 태그가 %2 인가?", "_0_.CompareTag(_1_)", Code("gameObject", CType.GameObject), Txt("Player"));
        }

        // ------------------------------------------------------------------ 판단

        static void DefineJudge()
        {
            Pred("true", Judge, "참", "true");
            Pred("false", Judge, "거짓", "false");
            Pred("compare", Judge, "%1 %2 %3", "(_0_ _op1_ _2_)",
                new ArgSpec { Kind = ArgKind.Number, Type = CType.Any, Default = "10" },
                Drop(CType.Any, ("=", "=="), ("≠", "!="), (">", ">"), ("<", "<"), ("≥", ">="), ("≤", "<=")),
                new ArgSpec { Kind = ArgKind.Number, Type = CType.Any, Default = "10" });
            Pred("and_or", Judge, "%1 %2 %3", "(_0_ _op1_ _2_)", Bool(), Drop(CType.Any, ("그리고", "&&"), ("또는", "||")), Bool());
            Pred("not", Judge, "%1 (이)가 아니다", "!(_0_)", Bool());
            Pred("is_null", Judge, "%1 이(가) 비어 있는가? (null)", "(_0_ == null)", Code("gameObject", CType.Any));
        }

        // ------------------------------------------------------------------ 계산

        static void DefineCalc()
        {
            // untyped number slots: "1" stays an int literal so "count + 1" keeps working for int fields
            Rep("arith", Calc, "%1 %2 %3", CType.Float, "(_0_ _op1_ _2_)", AnyNum("10"),
                Drop(CType.Any, ("+", "+"), ("-", "-"), ("x", "*"), ("/", "/"), ("나머지", "%")), AnyNum("10"));
            Rep("join", Calc, "%1 과(와) %2 합치기", CType.String, "(_0_ + _1_)",
                new ArgSpec { Kind = ArgKind.Text, Type = CType.Any, Default = "점수: " },
                new ArgSpec { Kind = ArgKind.Text, Type = CType.Any, Default = "10" });
            // the int version must come first: reading C#, whole-number arguments pick it
            Rep("random_int", Calc, "%1 부터 %2 전까지 무작위 정수", CType.Int, "Random.Range(_0_, _1_)", Int(0), Int(10));
            Rep("random", Calc, "%1 부터 %2 사이의 무작위 수", CType.Float, "Random.Range(_0_, _1_)", FNum(0), FNum(10));
            Rep("abs_int", Calc, "%1 의 절댓값 (정수)", CType.Int, "Mathf.Abs(_0_)", Int(-5));
            Rep("math", Calc, "%1 의 %2", CType.Float, "Mathf._op1_(_0_)", FNum(10),
                Drop(CType.Any, ("절댓값", "Abs"), ("제곱근", "Sqrt"), ("반올림", "Round"), ("내림", "Floor"),
                    ("올림", "Ceil"), ("사인", "Sin"), ("코사인", "Cos")));
            Rep("clamp_int", Calc, "%1 을(를) %2 ~ %3 사이로 (정수)", CType.Int, "Mathf.Clamp(_0_, _1_, _2_)", Int(5), Int(0), Int(10));
            Rep("clamp", Calc, "%1 을(를) %2 ~ %3 사이로", CType.Float, "Mathf.Clamp(_0_, _1_, _2_)", FNum(5), FNum(0), FNum(10));
            Rep("delta_time", Calc, "프레임 시간 (deltaTime)", CType.Float, "Time.deltaTime");
            Rep("time", Calc, "게임 시작 후 시간 (초)", CType.Float, "Time.time");
            Rep("to_int", Calc, "%1 의 정수 부분", CType.Int, "(int)(_0_)", Num(3.7));
            Rep("to_text", Calc, "%1 을(를) 글자로", CType.String, "_0_.ToString()", Code("0", CType.Any));
        }

        // ------------------------------------------------------------------ 변수

        static void DefineVars()
        {
            VarGet = Rep("var_get", Vars, "%1", "$0", "_0_", Dyn(CType.Any, FieldOptions));
            Cmd("var_set", Vars, "%1 을(를) %2 (으)로 정하기", "_0_ = _1_;", Dyn(CType.Any, FieldOptions),
                new ArgSpec { Kind = ArgKind.Number, Type = "$0", Default = "0" });
            Cmd("var_add", Vars, "%1 에 %2 만큼 더하기", "_0_ += _1_;", Dyn(CType.Any, FieldOptions),
                new ArgSpec { Kind = ArgKind.Number, Type = "$0", Default = "1" });
            Cmd("var_sub", Vars, "%1 에서 %2 만큼 빼기", "_0_ -= _1_;", Dyn(CType.Any, FieldOptions),
                new ArgSpec { Kind = ArgKind.Number, Type = "$0", Default = "1" });
        }

        // ------------------------------------------------------------------ 코드 (general C#)

        static BlockDef Gen(BlockDef d) { d.Generic = true; return d; }

        static void DefineCode()
        {
            var Any = CType.Any;
            // statements
            Gen(Cmd("local_var", CodeCat, "지역 변수 %1 %2 = %3", "_0_ _1_ = _2_;", Ident("var"), Ident("value"), Code("0")));
            Gen(Cmd("local_var_empty", CodeCat, "지역 변수 %1 %2 만들기", "_0_ _1_;", Ident("float"), Ident("value")));
            Gen(Cmd("assign", CodeCat, "%1 %2 %3", "_0_ _op1_ _2_;", Code("value"),
                Drop(Any, ("=", "="), ("+=", "+="), ("-=", "-="), ("*=", "*="), ("/=", "/="), ("%=", "%="),
                    ("|=", "|="), ("&=", "&="), ("^=", "^="), ("??=", "??=")), Code("0")));
            Gen(Cmd("increment", CodeCat, "%1 을(를) 1 늘리기 (++)", "_0_++;", Code("count")));
            Gen(Cmd("decrement", CodeCat, "%1 을(를) 1 줄이기 (--)", "_0_--;", Code("count")));
            var ret = Gen(Cmd("return_value", CodeCat, "%1 돌려주기 (return)", "return _0_;", Code("0")));
            ret.Terminal = true;
            Gen(Cmd("yield_value", CodeCat, "기다리기 yield return %1", "yield return _0_;", Code("null"))).Yields = true;
            Gen(C("foreach", CodeCat, "%3 의 각 %1 %2 마다", "foreach (_0_ _1_ in _2_)\n{\n_S0_;\n}", Ident("var"), Ident("item"), Code("items")));
            Gen(C("for_range", CodeCat, "%1 을(를) %2 부터 %3 전까지 하나씩 늘리며", "for (int _0_ = _1_; _0_ < _2_; _0_++)\n{\n_S0_;\n}", Ident("i"), Code("0"), Code("10")));
            CallStatement = Gen(Cmd("exec", CodeCat, "%1 실행하기", "_0_;", Code("DoSomething()")));

            // values: method calls with up to 4 arguments, object creation, member/index access, ?:, casts
            string[] holes = { "", "_2_", "_2_, _3_", "_2_, _3_, _4_", "_2_, _3_, _4_, _5_" };
            string[] labels = { "", "%3", "%3, %4", "%3, %4, %5", "%3, %4, %5, %6" };
            for (int n = 0; n <= 4; n++)
            {
                var args = new List<ArgSpec> { Code("target"), Ident("Method") };
                for (int k = 0; k < n; k++) args.Add(Code("0"));
                Gen(Rep("call" + n, CodeCat, "%1 . %2 ( " + labels[n] + " )", Any, "_0_._1_(" + holes[n] + ")", args.ToArray()));
            }
            for (int n = 0; n <= 4; n++)
            {
                var args = new List<ArgSpec> { Ident("Method") };
                for (int k = 0; k < n; k++) args.Add(Code("0"));
                string h = string.Join(", ", Enumerable.Range(1, n).Select(k => "_" + k + "_"));
                string l = string.Join(", ", Enumerable.Range(2, n).Select(k => "%" + k));
                Gen(Rep("fcall" + n, CodeCat, "%1 ( " + l + " )", Any, "_0_(" + h + ")", args.ToArray()));
            }
            for (int n = 0; n <= 4; n++)
            {
                var args = new List<ArgSpec> { Ident("Vector3") };
                for (int k = 0; k < n; k++) args.Add(Code("0"));
                string h = string.Join(", ", Enumerable.Range(1, n).Select(k => "_" + k + "_"));
                string l = string.Join(", ", Enumerable.Range(2, n).Select(k => "%" + k));
                Gen(Rep("new" + n, CodeCat, "새 %1 ( " + l + " )", Any, "new _0_(" + h + ")", args.ToArray()));
            }
            Gen(Rep("member", CodeCat, "%1 의 %2", Any, "_0_._1_", Code("target"), Ident("value")));
            Gen(Rep("index", CodeCat, "%1 [ %2 ]", Any, "_0_[_1_]", Code("list"), Code("0")));
            Gen(Rep("ternary", CodeCat, "%1 이면 %2 아니면 %3", Any, "(_0_ ? _1_ : _2_)", Bool(), Code("1"), Code("0")));
            Gen(Rep("cast", CodeCat, "%2 을(를) %1 (으)로", Any, "((_0_)_1_)", Ident("int"), Code("value")));
            // a local variable, a property chain…: filled in by the importer, not matched by its template
            NameValue = Rep("name", CodeCat, "%1", Any, "_0_", Ident("value"));
            NameValue.Importable = false;
        }

        // ------------------------------------------------------------------ C# 직접

        static void DefineAdvanced()
        {
            RawStatement = Cmd("raw_stmt", Advanced, "C# %1", null, Code("Debug.Log(\"안녕\");"));
            RawStatement.Importable = false;
            RawExpression = Rep("raw_expr", Advanced, "C# %1", CType.Any, null, Code("0"));
            RawExpression.Importable = false;
            RawMember = Cmd("raw_member", Advanced, "클래스 멤버 C# %1", null, Code("public int count;"));
            RawMember.Importable = false;
            RawMember.Terminal = true;
        }
    }
}
