# 真实深圳湾 Unity iPhone 游戏

真实地图驾驶：卫星地面 + 9,561 栋 OSM 真实建筑（照片玻璃幕墙立面、屋顶按高度分色）
+ 真实路网 + 春笋/春茧/湾区之光摩天轮/深圳湾大桥。

## 打开方式（Mac）
1. Unity Hub 安装 Unity 6 (6000.0.x)，iOS Build Support 模块
2. Unity Hub -> Add -> 选这个文件夹
3. 打开任意空场景，按 Play 即可（Bootstrap 自动建城，不用摆物体）
4. 操作：WASD/方向键，空格刹车；手机触屏按钮在屏幕上

## 出 iPhone 包
1. File -> Build Settings -> iOS -> Switch Platform
2. Player Settings: Bundle Identifier 改成自己的，如 com.yourname.shenzhenbay
3. Build 出 Xcode 工程，Xcode 打开，选自己的 Apple ID 签名
4. 连 iPhone 运行；真机调试免费 Apple ID 即可（7 天过期），
   TestFlight/上架需要 Apple Developer 个人账号 $99/年（游戏不需要组织账号）

## 数据
- Assets/Resources/game_data.json: OSM 建筑/道路/地标坐标（米，东=x，北=z；p 为扁平 [x0,y0,x1,y1,...]，JsonUtility 不支持嵌套 List）
- Assets/Resources/satellite.jpg: 卫星地面
- Assets/Resources/facade.jpg: 照片级玻璃幕墙立面

出生点：滨海大道东向（200,-68），春笋/春茧在右前方。
